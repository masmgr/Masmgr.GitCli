using System;
using System.Linq;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class WorktreeCommandTests
    {
        [Fact]
        public async Task MergeAsync_ChecksAncestryWhenHeadIsUnchanged()
        {
            var id = new string('a', 40);
            var recorder = new RecordingGitCommandExecutor();
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, id, "", TimeSpan.Zero);
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);
            await repo.MergeAsync("feature");
            var target = Assert.Single(recorder.Requests, r => r.Arguments.Contains("feature^{commit}"));
            Assert.Equal(new[] { "rev-parse", "--verify", "--quiet", "feature^{commit}" }, target.Arguments);
            Assert.Equal(new[] { "ls-files", "--unmerged", "-z" }, recorder.SingleRequest("ls-files").Arguments);
            var ancestry = recorder.SingleRequest("merge-base");
            Assert.Equal(new[] { "merge-base", "--is-ancestor", id, id }, ancestry.Arguments);
        }

        [Theory]
        [InlineData(0, "fatal: cannot inspect index")]
        [InlineData(128, "fatal: invalid upstream")]
        public async Task FailedConflictCheck_PreservesTheFirstGitError(int exitCode, string expectedError)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, new string('a', 40), "", TimeSpan.Zero);
            recorder.CommandResults["rebase"] = new GitCommandResult(exitCode, "", exitCode == 0 ? "" : "fatal: invalid upstream", TimeSpan.Zero);
            recorder.CommandResults["diff"] = new GitCommandResult(128, "", "fatal: cannot inspect index", TimeSpan.Zero);

            var failure = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() =>
                recorder.CreateRepository(temp.Path).RebaseAsync("main"));

            Assert.Equal(expectedError, failure.StandardError);
            var check = recorder.SingleRequest("diff");
            Assert.Equal(new[] { "diff", "--name-only", "--diff-filter=U", "-z" }, check.Arguments);
        }

        [Fact]
        public async Task FailedIndexProbe_StopsBeforeHistoryMutation()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            recorder.CommandResults["ls-files"] = new GitCommandResult(128, "", "fatal: broken index", TimeSpan.Zero);

            var failure = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() =>
                recorder.CreateRepository(temp.Path).RebaseAsync("upstream"));

            Assert.Equal("fatal: broken index", failure.StandardError);
            Assert.Collection(recorder.Requests,
                request => Assert.Equal("rev-parse", request.Arguments[0]),
                request => Assert.Equal(new[] { "ls-files", "--unmerged", "-z" }, request.Arguments));
        }

        [Fact]
        public async Task StashClear_DoesNotPassASelector()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Stashes.ClearAsync();
            Assert.Equal(new[] { "stash", "clear" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task Submodules_ForwardRecursiveInitAndRemoteFlags()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Submodules.ListAsync(recursive: true);
            Assert.Equal(new[] { "submodule", "status", "--recursive" }, Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Submodules.UpdateAsync(new SubmoduleUpdateOptions { Init = true, Recursive = true, Remote = true });
            Assert.Equal(new[] { "submodule", "update", "--init", "--recursive", "--remote" }, Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Submodules.SyncAsync(recursive: true);
            Assert.Equal(new[] { "submodule", "sync", "--recursive" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task Sequencers_ForwardMainlineAndRebaseOptions()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.CherryPickAsync("abc123", options: new CherryPickOptions { NoCommit = true, MainlineParentNumber = 1 });
            Assert.Equal(new[] { "cherry-pick", "--no-commit", "-m", "1", "abc123" }, recorder.SingleRequest("cherry-pick").Arguments);

            recorder.Requests.Clear();
            await repo.RevertAsync("abc123", options: new RevertOptions { NoCommit = true, MainlineParentNumber = 1 });
            Assert.Equal(new[] { "revert", "--no-edit", "--no-commit", "-m", "1", "abc123" }, recorder.SingleRequest("revert").Arguments);

            recorder.Requests.Clear();
            await repo.RebaseAsync("main", new RebaseOptions { AutoStash = true, Onto = "base" });
            Assert.Equal(new[] { "rebase", "--autostash", "--onto", "base", "main" }, recorder.SingleRequest("rebase").Arguments);
        }
    }
}
