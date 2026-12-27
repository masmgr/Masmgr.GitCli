using System;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Options;
using Xunit;
using static Masmgr.GitCli.Tests.Execution.CommandValidation;

namespace Masmgr.GitCli.Tests.Execution
{
    public class NumericOptionValidationTests
    {
        [Fact]
        public Task QueryCommits_RejectsNegativeCount() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.Commits.QueryByAsync(new LogOptions { MaxCount = -1 }));

        [Fact]
        public Task QuerySummaries_RejectsNegativeSkip() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.Commits.QuerySummariesAsync(new LogOptions { Skip = -1 }));

        [Fact]
        public Task ComparePatch_RejectsNegativeContext() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.Diff.ComparePatchAsync(options: new DiffOptions { ContextLines = -1 }));

        [Fact]
        public Task CherryPick_RejectsZeroMainlineParent() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.CherryPickAsync("HEAD", options: new CherryPickOptions { MainlineParentNumber = 0 }));

        [Fact]
        public Task Revert_RejectsNegativeMainlineParent() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.RevertAsync("HEAD", options: new RevertOptions { MainlineParentNumber = -1 }));

        [Fact]
        public Task Blame_RejectsZeroStartLine() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.BlameAsync("file", new BlameOptions { StartLine = 0 }));

        [Fact]
        public Task Blame_RejectsEndBeforeStart() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.BlameAsync("file", new BlameOptions { StartLine = 3, EndLine = 2 }));

        [Fact]
        public Task RemoveStash_RejectsNegativeIndex() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(repo => repo.Stashes.RemoveAsync(-1));

        [Fact]
        public Task StreamCommits_RejectsNegativeCountOnFirstRead() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(async repo =>
            {
                await using var log = repo.Commits.StreamAsync(new LogOptions { MaxCount = -1 }).GetAsyncEnumerator();
                await log.MoveNextAsync();
            });

        [Fact]
        public async Task QueryCommits_AcceptsZeroCountAndSkip()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            recorder.CommandResults["show-ref"] = new GitCommandResult(0, new string('a', 40), "", TimeSpan.Zero);
            await recorder.CreateRepository(temp.Path).Commits.QueryByAsync(new LogOptions { MaxCount = 0, Skip = 0 });

            var log = recorder.SingleRequest("log").Arguments;
            Assert.Contains("--max-count=0", log);
            Assert.Contains("--skip=0", log);
        }

        [Fact]
        public async Task ComparePatch_AcceptsZeroContext()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            await recorder.CreateRepository(temp.Path).Diff.ComparePatchAsync(options: new DiffOptions { ContextLines = 0 });

            Assert.Contains("-U0", recorder.SingleRequest("diff").Arguments);
        }
    }
}
