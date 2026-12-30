using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class IndexCommandTests
    {
        [Theory]
        [InlineData(".")]
        [InlineData("./")]
        [InlineData("nested/../")]
        public async Task GetFileStatus_RejectsTheWorktreeRootBeforeQueryingGit(string path)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAsync<ArgumentException>(nameof(path), () => repo.GetFileStatusAsync(path));
            Assert.Empty(recorder.Requests);
        }

        [Theory]
        [InlineData("status", "? nested/file\0")]
        [InlineData("ls-files", "nested/file\0")]
        public async Task GetFileStatus_RejectsDirectoryMatchesEvenWhenTheDirectoryIsGone(string command, string output)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            recorder.CommandResults[command] = new GitCommandResult(0, output, "", TimeSpan.Zero);

            await Assert.ThrowsAsync<ArgumentException>("path", () => recorder.CreateRepository(temp.Path).GetFileStatusAsync("nested"));

            var expected = command == "status"
                ? new[] { "--literal-pathspecs", "status", "--porcelain=v2", "-z", "--untracked-files=all", "--ignored", "--", "nested" }
                : new[] { "--literal-pathspecs", "ls-files", "-z", "--", "nested" };
            Assert.Equal(expected, recorder.SingleRequest(command).Arguments);
        }

        [Theory]
        [InlineData("status", "? File\0")]
        [InlineData("ls-files", "File\0")]
        [InlineData("status", "? File/child\0")]
        [InlineData("ls-files", "File/child\0")]
        [InlineData("status", "? filename\0")]
        [InlineData("ls-files", "filename\0")]
        public async Task GetFileStatus_RejectsUnrelatedPathsEvenWhenTheyDifferOnlyInCase(string command, string output)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            recorder.CommandResults[command] = new GitCommandResult(0, output, "", TimeSpan.Zero);

            await Assert.ThrowsAsync<InvalidDataException>(() => recorder.CreateRepository(temp.Path).GetFileStatusAsync("file"));
        }

        [Fact]
        public async Task GetFileStatus_CombinesOnlyFlagsForTheRequestedFile()
        {
            using var temp = new Integration.TempDirectory();
            var id = new string('a', 40);
            var output = $"1 D. N... 100644 000000 000000 {id} {id} file\0? file\0! file/old\0";
            var recorder = new RecordingGitCommandExecutor(stdout: output);

            var state = await recorder.CreateRepository(temp.Path).GetFileStatusAsync("./file");

            Assert.Equal(FileStatus.DeletedFromIndex | FileStatus.NewInWorkdir, state);
            Assert.Single(recorder.Requests);
        }

        [Fact]
        public async Task RetrieveStatus_IncludesUntrackedFilesWhenRequestingIgnoredMatches()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            await repo.RetrieveStatusAsync(new StatusOptions { IncludeUntracked = false, IncludeIgnored = true });
            var args = recorder.SingleRequest("status").Arguments;
            Assert.Contains("--untracked-files=all", args);
            Assert.Contains("--ignored=matching", args);
        }

        [Fact]
        public async Task Stage_TreatsLeadingDashAsALiteralPath()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            await recorder.CreateRepository(temp.Path).StageAsync("-literal");

            Assert.Equal(new[] { "--literal-pathspecs", "add", "--", "-literal" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task StageByPathSpec_PreservesGlob()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            await recorder.CreateRepository(temp.Path).StageByPathSpecAsync("*.txt");

            Assert.Equal(new[] { "add", "--", "*.txt" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task Unstage_ConfirmsUnbornBranchBeforeRemovingFromIndex()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            recorder.Respond = request => request.Arguments.Contains("--hash")
                ? new GitCommandResult(128, "", "fatal: 'HEAD' - not a valid ref\n", TimeSpan.Zero) : null;
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(0, "refs/heads/main\n", "", TimeSpan.Zero);
            recorder.CommandResults["show-ref"] = new GitCommandResult(1, "", "", TimeSpan.Zero);
            await recorder.CreateRepository(temp.Path).UnstageAsync("file");
            Assert.Collection(recorder.Requests,
                r => Assert.Equal(new[] { "show-ref", "--verify", "--hash", "HEAD" }, r.Arguments),
                r => Assert.Equal(new[] { "symbolic-ref", "-q", "HEAD" }, r.Arguments),
                r => Assert.Equal(new[] { "show-ref", "--verify", "--quiet", "refs/heads/main" }, r.Arguments),
                r => Assert.Equal(new[] { "--literal-pathspecs", "rm", "--cached", "-f", "-r", "--", "file" }, r.Arguments));
        }

        [Theory]
        [InlineData("refs/heads/\n")]
        [InlineData("refs/heads/topic\nextra\n")]
        public async Task Unstage_RejectsMalformedSymbolicHeadBeforeIndexChanges(string output)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            recorder.CommandResults["show-ref"] = new GitCommandResult(1, "", "", TimeSpan.Zero);
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(0, output, "", TimeSpan.Zero);

            await Assert.ThrowsAsync<InvalidDataException>(() => recorder.CreateRepository(temp.Path).UnstageAsync("file"));

            Assert.Collection(recorder.Requests,
                r => Assert.Equal("show-ref", r.CommandName()),
                r => Assert.Equal("symbolic-ref", r.CommandName()));
        }

        [Fact]
        public async Task StageAndUnstage_PassMultipleLiteralPaths()
        {
            var head = new string('a', 40);
            var recorder = new RecordingGitCommandExecutor(stdout: head);
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.StageAsync(new[] { "a.cs", "b.cs" });
            Assert.Equal(new[] { "--literal-pathspecs", "add", "--", "a.cs", "b.cs" }, Assert.Single(recorder.TakeRequests()).Arguments);

            await repo.UnstageAsync(new[] { "a.cs", "b.cs" });
            Assert.Equal(new[] { "--literal-pathspecs", "restore", "--staged", "--source=" + head + "^{commit}", "--", "a.cs", "b.cs" },
                recorder.SingleRequest("restore").Arguments);
        }

        [Fact]
        public async Task StageAndUnstage_ByPathSpecPreserveGlob()
        {
            using var temp = new Integration.TempDirectory();
            var head = new string('a', 40);
            var recorder = new RecordingGitCommandExecutor(stdout: head);
            var repo = recorder.CreateRepository(temp.Path);

            Assert.Throws<ArgumentException>(() => repo.StageByPathSpec(" "));
            Assert.Empty(recorder.Requests);

            repo.StageByPathSpec("*.cs", new StageOptions { UpdateOnly = true });
            Assert.Equal(new[] { "add", "--update", "--", "*.cs" }, recorder.SingleRequest("add").Arguments);
            await repo.UnstageByPathSpecAsync("*.cs");
            Assert.Equal(new[] { "restore", "--staged", "--source=" + head + "^{commit}", "--", "*.cs" },
                recorder.SingleRequest("restore").Arguments);
        }
    }
}
