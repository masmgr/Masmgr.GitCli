using System;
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
            var recorder = new RecordingGitCommandExecutor(stdout: id);
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);
            await repo.MergeAsync("feature");
            Assert.Equal(new[] { "rev-parse", "--verify", "--quiet", "feature^{commit}" }, recorder.Requests[1].Arguments);
            Assert.Equal(new[] { "ls-files", "--unmerged", "-z" }, recorder.Requests[2].Arguments);
            Assert.Equal(new[] { "merge-base", "--is-ancestor", id, id }, recorder.Requests[5].Arguments);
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
            Assert.Equal(new[] { "submodule", "status", "--recursive" }, recorder.Requests[0].Arguments);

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
            Assert.Equal(new[] { "cherry-pick", "--no-commit", "-m", "1", "abc123" }, recorder.Requests[2].Arguments);

            recorder.Requests.Clear();
            await repo.RevertAsync("abc123", options: new RevertOptions { NoCommit = true, MainlineParentNumber = 1 });
            Assert.Equal(new[] { "revert", "--no-edit", "--no-commit", "-m", "1", "abc123" }, recorder.Requests[2].Arguments);

            recorder.Requests.Clear();
            await repo.RebaseAsync("main", new RebaseOptions { AutoStash = true, Onto = "base" });
            Assert.Equal(new[] { "rebase", "--autostash", "--onto", "base", "main" }, recorder.Requests[2].Arguments);
        }
    }
}
