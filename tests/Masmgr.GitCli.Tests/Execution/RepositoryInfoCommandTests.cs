using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class RepositoryInfoCommandTests
    {
        [Theory]
        [InlineData(".git\nunexpected\nHEAD\n")]
        [InlineData("\nfalse\nHEAD\n")]
        [InlineData(".git\nfalse\n")]
        [InlineData(".git\nfalse\n/worktree\nHEAD\nextra\n")]
        public async Task GetInfo_RejectsMalformedMetadataBeforeCheckingSymbolicHead(string output)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: output);
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAsync<InvalidDataException>(() => repo.GetInfoAsync());

            Assert.Equal(new[] { "rev-parse", "--git-dir", "--is-bare-repository", "--show-toplevel", "--symbolic-full-name", "--verify", "--quiet", "HEAD" },
                Assert.Single(recorder.Requests).Arguments);
        }

        [Theory]
        [InlineData("")]
        [InlineData("relative\n")]
        [InlineData("C:folder\n")]
        [InlineData("\\folder\n")]
        [InlineData("/worktree\nextra\n")]
        public async Task GetInfo_RejectsInvalidTopLevel(string topLevel)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: ".git\nfalse\n" + topLevel + "HEAD\n");
            await Assert.ThrowsAsync<InvalidDataException>(() => recorder.CreateRepository(temp.Path).GetInfoAsync());
        }

        [Fact]
        public async Task Snapshot_UsesKnownHeadStateForAmbiguousStatusHeader()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var id = new string('a', 40);
            var status = $"# branch.oid {id}\0# branch.head (detached)\0";
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, $".git\nfalse\n{temp.Path}\nrefs/heads/(detached)\n", "", TimeSpan.Zero);
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(0, "refs/heads/(detached)\n", "", TimeSpan.Zero);
            recorder.CommandResults["status"] = new GitCommandResult(0, status, "", TimeSpan.Zero);

            var snapshot = await recorder.CreateRepository(temp.Path).GetSnapshotAsync();
            Assert.False(snapshot.Info.IsHeadDetached);
            Assert.Equal("(detached)", snapshot.Status!.BranchName);
            Assert.Equal("refs/heads/(detached)", snapshot.Head!.CanonicalName);
            Assert.Collection(recorder.Requests,
                request => Assert.Equal("rev-parse", request.CommandName()),
                request => Assert.Equal("symbolic-ref", request.CommandName()),
                request => Assert.Equal("status", request.CommandName()),
                request => Assert.Equal("config", request.CommandName()));
        }

        [Fact]
        public void DefaultSignature_ReadsEffectiveUserConfig()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            Assert.Null(repo.GetDefaultSignature());
            Assert.Equal(new[] { "config", "--null", "--get-regexp", "^user[.](name|email)$" }, Assert.Single(recorder.Requests).Arguments);
        }
    }
}
