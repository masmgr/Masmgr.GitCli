using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class CommitCommandTests
    {
        private static readonly string Tip = new string('a', 40);

        private static RecordingGitCommandExecutor WithHead(int exitCode = 0, string stdout = "", string stderr = "")
        {
            var recorder = new RecordingGitCommandExecutor(exitCode, stdout, stderr);
            recorder.CommandResults["show-ref"] = new GitCommandResult(0, Tip + "\n", "", TimeSpan.Zero);
            return recorder;
        }

        [Fact]
        public async Task InvalidCommitId_FailsEveryHistoryReader()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = WithHead(stdout: "invalid" + new string('\0', 10));
            var repo = recorder.CreateRepository(temp.Path);
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Commits.QueryByAsync());
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                await foreach (var _ in repo.Commits.StreamAsync()) { }
            });
            recorder.CommandResults["log"] = new GitCommandResult(0, "bad\0\0\0\0", "", TimeSpan.Zero);
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Commits.QuerySummariesAsync());
        }

        private static GitCommandRequest TakeImplicitLog(RecordingGitCommandExecutor recorder)
        {
            var requests = recorder.TakeRequests();
            Assert.Collection(requests,
                r => Assert.Equal(new[] { "show-ref", "--verify", "--hash", "HEAD" }, r.Arguments),
                r => Assert.Equal("log", r.CommandName()));
            Assert.Contains(Tip + "^{commit}", requests[1].Arguments);
            return requests[1];
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task MissingHead_RequiresAnAbsentLocalBranchBeforeReturningEmptyHistory(bool unborn)
        {
            using var temp = new Integration.TempDirectory();
            const string message = "fatal: 'HEAD' - not a valid ref\n";
            var recorder = new RecordingGitCommandExecutor();
            recorder.Respond = request => request.Arguments.Contains("--hash")
                ? new GitCommandResult(128, "", message, TimeSpan.Zero) : null;
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(0, "refs/heads/main\u3000\r\n", "", TimeSpan.Zero);
            recorder.CommandResults["show-ref"] = new GitCommandResult(unborn ? 1 : 0, "", "", TimeSpan.Zero);
            var repo = recorder.CreateRepository(temp.Path);
            if (unborn)
            {
                Assert.Empty(await repo.Commits.QueryByAsync());
            }
            else
            {
                var error = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Commits.QueryByAsync());
                Assert.Equal(message, error.StandardError);
            }
            Assert.Collection(recorder.Requests,
                r => Assert.Equal(new[] { "show-ref", "--verify", "--hash", "HEAD" }, r.Arguments),
                r => Assert.Equal(new[] { "symbolic-ref", "-q", "HEAD" }, r.Arguments),
                r => Assert.Equal(new[] { "show-ref", "--verify", "--quiet", "refs/heads/main\u3000" }, r.Arguments));
        }

        [Theory]
        [InlineData(1, "fatal: your current branch 'main' does not have any commits yet")]
        [InlineData(128, "fatal: your current branch 'main' does not have any commits yet")]
        [InlineData(128, "fatal: your current branch 'main' does not have any commits yet\nfatal: corrupted object")]
        public async Task ImplicitLogFailure_PropagatesAfterResolvingHead(int exitCode, string message)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = WithHead(exitCode, stderr: message);
            var repo = recorder.CreateRepository(temp.Path);
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Commits.QueryByAsync());
            TakeImplicitLog(recorder);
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
            Assert.Equal("log", Assert.Single(recorder.Requests).CommandName());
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

            var firstArgs = Assert.Single(recorder.TakeRequests()).Arguments;
            Assert.Contains("--first-parent", firstArgs);
            Assert.Contains("--since=" + since.ToString("O"), firstArgs);
            Assert.Contains("--until=" + until.ToString("O"), firstArgs);
            Assert.Contains("main", firstArgs);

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
            var recorder = WithHead();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Commits.QuerySummariesAsync(new LogOptions { MaxCount = 2 });
            Assert.Equal(new[] { "log", "--no-show-signature", "--format=%H%x00%s%x00%an%x00%aI", "-z", "--max-count=2", Tip + "^{commit}", "--" }, TakeImplicitLog(recorder).Arguments);
        }

        [Fact]
        public async Task History_UsesBoundedQueriesAndLiteralPaths()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = WithHead();
            var repo = recorder.CreateRepository(temp.Path);

            repo.Commits.GetRecent(3);
            Assert.Contains("--max-count=3", TakeImplicitLog(recorder).Arguments);

            await repo.Commits.GetFileHistoryAsync("a[1]");
            var history = TakeImplicitLog(recorder);
            Assert.Equal(new[] { "--literal-pathspecs", "log", "--no-show-signature", "--format=" + Masmgr.GitCli.Parsers.LogParser.WireFormat, "-z", Tip + "^{commit}", "--", "a[1]" },
                history.Arguments);

            repo.Commits.GetRange("v1", "v2");
            Assert.Contains("v1..v2", Assert.Single(recorder.TakeRequests()).Arguments);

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
            var recorder = WithHead();
            recorder.CommandResults["log"] = new GitCommandResult(0, wire + wire, "", TimeSpan.Zero);
            var repo = recorder.CreateRepository(temp.Path);

            var buffered = await repo.Commits.QueryByAsync();
            var bufferedArgs = TakeImplicitLog(recorder).Arguments;
            var index = 0;
            await foreach (var commit in repo.Commits.StreamAsync())
            {
                Assert.Equal(buffered[index].Message, commit.Message);
                index++;
            }

            Assert.Equal(2, index);
            Assert.Equal(bufferedArgs, TakeImplicitLog(recorder).Arguments);
        }

        [Theory]
        [InlineData("incomplete")]
        [InlineData("partial\0record\0")]
        public async Task StreamAsync_RejectsTruncatedFieldsAndRecords(string output)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = WithHead(stdout: output);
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
            var recorder = WithHead(128, stdout: "partial", stderr: message);
            var repo = recorder.CreateRepository(temp.Path);
            await using var commits = repo.Commits.StreamAsync().GetAsyncEnumerator();

            var error = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => commits.MoveNextAsync().AsTask());
            Assert.Equal(message, error.StandardError);
            TakeImplicitLog(recorder);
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
            var recorder = WithHead(stdout: wire);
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
            var repo = WithHead(stdout: wire).CreateRepository(temp.Path);
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Commits.QuerySummariesAsync());
        }
    }
}
