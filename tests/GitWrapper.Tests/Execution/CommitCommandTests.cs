using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class CommitCommandTests
    {
        [Fact]
        public async Task ImplicitLogFailure_RequiresAnAbsentLocalBranch()
        {
            using var temp = new Integration.TempDirectory();
            const string message = "fatal: your current branch 'main\u3000' does not have any commits yet\n";
            var recorder = new RecordingGitCommandExecutor();
            recorder.CommandResults["log"] = new GitCommandResult(128, "", message, TimeSpan.Zero);
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(0, "refs/heads/main\u3000\r\n", "", TimeSpan.Zero);
            var repo = recorder.CreateRepository(temp.Path);
            var error = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Commits.QueryByAsync());
            Assert.Equal(message, error.StandardError);
            var check = recorder.SingleRequest("show-ref");
            Assert.Equal(new[] { "show-ref", "--verify", "--quiet", "refs/heads/main\u3000" }, check.Arguments);
        }

        [Theory]
        [InlineData(1, "fatal: your current branch 'main' does not have any commits yet")]
        [InlineData(128, "fatal: your current branch 'main' does not have any commits yet\nfatal: corrupted object")]
        public async Task ImplicitLogFailure_RequiresAnIsolatedFatalDiagnostic(int exitCode, string message)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(exitCode, stderr: message);
            var repo = recorder.CreateRepository(temp.Path);
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Commits.QueryByAsync());
            Assert.Equal("log", Assert.Single(recorder.Requests).Arguments[0]);
        }

        [Fact]
        public async Task ExplicitRange_NeverFallsBackToCheckingHead()
        {
            using var temp = new Integration.TempDirectory();
            const string message = "fatal: your current branch 'main' does not have any commits yet";
            var recorder = new RecordingGitCommandExecutor(128, stderr: message);
            var repo = recorder.CreateRepository(temp.Path);
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() =>
                repo.Commits.QueryByAsync(new LogOptions { ExcludeReachableFrom = "missing" }));
            Assert.Equal("log", Assert.Single(recorder.Requests).Arguments[0]);
        }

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

            var firstArgs = Assert.Single(recorder.Requests).Arguments;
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
            Assert.Equal(2, recorder.Requests.Count);
            Assert.All(recorder.Requests, r => Assert.Equal(new[] { "rev-parse", "--verify", "--quiet", "main^{commit}" }, r.Arguments));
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
            Assert.Contains("--max-count=3", recorder.SingleRequest("log").Arguments);
            recorder.Requests.Clear();
            await repo.Commits.GetFileHistoryAsync("a[1]");
            Assert.Contains(":(literal)a[1]", recorder.SingleRequest("log").Arguments);
            recorder.Requests.Clear();
            repo.Commits.GetRange("v1", "v2");
            Assert.Contains("v1..v2", recorder.SingleRequest("log").Arguments);
            recorder.Requests.Clear();
            Assert.Throws<ArgumentOutOfRangeException>(() => repo.Commits.GetRecent(-1));
            Assert.Throws<ArgumentException>(() => repo.Commits.GetRange("--all", "HEAD"));
            Assert.Throws<ArgumentException>(() => repo.Commits.GetFileHistory(" "));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task StreamAsync_AcceptsSynchronousWritesAndMatchesBufferedLog()
        {
            using var temp = new Integration.TempDirectory();
            var id = new string('a', 40);
            const string timestamp = "2026-01-01T10:20:30+00:00";
            var wire = string.Join("\0", id, "", "A", "a@b", timestamp, "C", "c@d", timestamp, "題", "題\r\n\n本文\r", "");
            var recorder = new RecordingGitCommandExecutor { BinaryOutput = Encoding.UTF8.GetBytes(wire + wire) };
            recorder.CommandResults["log"] = new GitCommandResult(0, wire + wire, "", TimeSpan.Zero);
            var repo = recorder.CreateRepository(temp.Path);

            var buffered = await repo.Commits.QueryByAsync();
            var bufferedArgs = Assert.Single(recorder.Requests).Arguments;
            recorder.Requests.Clear();
            var index = 0;
            await foreach (var commit in repo.Commits.StreamAsync())
            {
                Assert.Equal(buffered[index].Message, commit.Message);
                index++;
            }

            Assert.Equal(2, index);
            Assert.Equal(bufferedArgs, Assert.Single(recorder.Requests).Arguments);
        }

        [Theory]
        [InlineData("incomplete")]
        [InlineData("partial\0record\0")]
        public async Task StreamAsync_RejectsTruncatedFieldsAndRecords(string output)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor { BinaryOutput = Encoding.UTF8.GetBytes(output) };
            var repo = recorder.CreateRepository(temp.Path);
            await using var commits = repo.Commits.StreamAsync().GetAsyncEnumerator();

            await Assert.ThrowsAsync<InvalidDataException>(() => commits.MoveNextAsync().AsTask());
        }

        [Theory]
        [InlineData("fatal: unable to read object")]
        [InlineData("fatal: your current branch 'main' does not have any commits yet")]
        public async Task StreamAsync_ReportsGitFailureBeforeIncompleteOutput(string message)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(128, stderr: message)
            {
                BinaryOutput = Encoding.UTF8.GetBytes("partial")
            };
            var repo = recorder.CreateRepository(temp.Path);
            await using var commits = repo.Commits.StreamAsync().GetAsyncEnumerator();

            var error = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => commits.MoveNextAsync().AsTask());
            Assert.Equal(message, error.StandardError);
            Assert.Equal("log", Assert.Single(recorder.Requests).Arguments[0]);
        }

        [Theory]
        [InlineData("partial")]
        [InlineData("partial\0tail\0")]
        [InlineData("partial\0tail")]
        public async Task IncompleteLogOutput_IsRejectedAcrossReadModes(string suffix)
        {
            using var temp = new Integration.TempDirectory();
            var id = new string('a', 40);
            const string date = "2026-01-01T10:20:30+00:00";
            var wire = string.Join("\0", id, "", "A", "a@b", date, "C", "c@d", date, "title", suffix);
            var recorder = new RecordingGitCommandExecutor(stdout: wire) { BinaryOutput = Encoding.UTF8.GetBytes(wire) };
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, id, "", TimeSpan.Zero);
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Commits.QueryByAsync());
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Commits.LookupAsync("HEAD"));
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                await foreach (var _ in repo.Commits.StreamAsync()) { }
            });
        }

        [Fact]
        public async Task IncompleteLogOutput_SummariesRequireTheFinalTerminator()
        {
            using var temp = new Integration.TempDirectory();
            var wire = new string('a', 40) + "\0title\0author\0date";
            var repo = new RecordingGitCommandExecutor(stdout: wire).CreateRepository(temp.Path);
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Commits.QuerySummariesAsync());
        }
    }
}
