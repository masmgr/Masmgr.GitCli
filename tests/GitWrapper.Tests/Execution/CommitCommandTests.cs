using System;
using System.Threading.Tasks;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class CommitCommandTests
    {
        [Fact]
        public async Task CommitQueryByAsync_BuildsAllLogOptionFlagsAndRanges()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            var since = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var until = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);

            await repo.Commits.QueryByAsync(new LogOptions
            {
                FirstParentOnly = true,
                Since = since,
                Until = until,
                IncludeReachableFrom = "main"
            });

            var firstArgs = recorder.Requests[0].Arguments;
            Assert.Contains("--first-parent", firstArgs);
            Assert.Contains("--since=" + since.ToString("O"), firstArgs);
            Assert.Contains("--until=" + until.ToString("O"), firstArgs);
            Assert.Contains("main", firstArgs);

            recorder.Requests.Clear();
            await repo.Commits.QueryByAsync(new LogOptions { ExcludeReachableFrom = "v1.0.0" });
            var excludeArgs = Assert.Single(recorder.Requests).Arguments;
            Assert.Contains("^v1.0.0", excludeArgs);
            Assert.Contains("HEAD", excludeArgs);
        }

        [Fact]
        public async Task CommitQueries_PropagateOperationalErrors()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(exitCode: 1, stderr: "fatal: unable to read repository");
            var repo = recorder.CreateRepository(temp.Path);
            await Assert.ThrowsAsync<Exceptions.GitException>(() => repo.Commits.LookupAsync("main"));
            await Assert.ThrowsAsync<Exceptions.GitException>(() => repo.Commits.ResolveIdAsync("main"));
            Assert.Equal(new[] { "rev-parse", "--verify", "--quiet", "main^{commit}" }, recorder.Requests[1].Arguments);
        }

        [Fact]
        public async Task Summaries_RequestOnlySummaryFields()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Commits.QuerySummariesAsync(new LogOptions { MaxCount = 2 });
            Assert.Equal(new[] { "log", "--format=%H%x00%s%x00%an%x00%aI", "-z", "--max-count=2", "--" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task History_UsesBoundedQueriesAndLiteralPaths()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            repo.Commits.GetRecent(3);
            Assert.Contains("--max-count=3", recorder.Requests[0].Arguments);
            await repo.Commits.GetFileHistoryAsync("a[1]");
            Assert.Contains(":(literal)a[1]", recorder.Requests[1].Arguments);
            repo.Commits.GetRange("v1", "v2");
            Assert.Contains("v1..v2", recorder.Requests[2].Arguments);
            Assert.Throws<ArgumentOutOfRangeException>(() => repo.Commits.GetRecent(-1));
            Assert.Throws<ArgumentException>(() => repo.Commits.GetRange("--all", "HEAD"));
            Assert.Throws<ArgumentException>(() => repo.Commits.GetFileHistory(" "));
            Assert.Equal(3, recorder.Requests.Count);
        }
    }
}
