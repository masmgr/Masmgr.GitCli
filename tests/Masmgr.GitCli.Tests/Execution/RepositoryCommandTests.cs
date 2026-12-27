using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class RepositoryCommandTests
    {
        [Fact]
        public async Task Status_DisablesOptionalIndexLocksForCustomExecutors()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            await repo.RetrieveStatusAsync();
            await repo.GetFileStatusAsync("file");
            await repo.StageAsync("file");
            await repo.ExecuteRawAsync(new[] { "status" });

            Assert.Collection(recorder.Requests,
                status => Assert.Equal("0", status.EnvironmentVariables?["GIT_OPTIONAL_LOCKS"]),
                literal => Assert.Equal("0", literal.EnvironmentVariables?["GIT_OPTIONAL_LOCKS"]),
                tracked => Assert.False(tracked.EnvironmentVariables!.ContainsKey("GIT_OPTIONAL_LOCKS")),
                stage => Assert.False(stage.EnvironmentVariables!.ContainsKey("GIT_OPTIONAL_LOCKS")),
                raw => Assert.False(raw.EnvironmentVariables!.ContainsKey("GIT_OPTIONAL_LOCKS")));
        }

        [Fact]
        public async Task SetupRequests_LeaveGitDirectoryAndWorktreeUnset()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var options = new GitRepositoryOptions { CommandExecutor = recorder };

            await GitRepository.InitAsync(temp.Path, repositoryOptions: options);
            await GitRepository.CloneAsync("source", temp.Path, new CloneOptions { IsBare = true }, options);
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, ".git\n", "", TimeSpan.Zero);
            await GitRepository.DiscoverAsync(temp.Path, options);

            Assert.Collection(recorder.Requests,
                request => AssertUnpinned(request, "init"),
                request => AssertUnpinned(request, "clone"),
                request => AssertUnpinned(request, "rev-parse"));

            static void AssertUnpinned(GitCommandRequest request, string command)
            {
                Assert.Equal(command, request.CommandName());
                Assert.Null(request.EnvironmentVariables!["GIT_DIR"]);
                Assert.Null(request.EnvironmentVariables["GIT_WORK_TREE"]);
            }
        }

        [Fact]
        public async Task BareClone_PinsOnlyGitDirectoryAfterSetup()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var options = new GitRepositoryOptions { CommandExecutor = recorder };
            var bare = await GitRepository.CloneAsync("source", temp.Path, new CloneOptions { IsBare = true }, options);
            recorder.TakeRequests();

            await bare.ExecuteRawAsync(new[] { "rev-parse", "--git-dir" });

            AssertPinnedRequest(Assert.Single(recorder.Requests), temp.Path, bare: true);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Status_PinsRepositoryAndDisablesOptionalLocks(bool bare)
        {
            var request = await RunPinnedAsync(bare, repo => repo.RetrieveStatusAsync());
            Assert.Equal("0", request.EnvironmentVariables!["GIT_OPTIONAL_LOCKS"]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task RawCommand_PinsRepository(bool bare) =>
            RunPinnedAsync(bare, repo => repo.ExecuteRawAsync(new[] { "status" }));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task BinaryRead_PinsRepository(bool bare)
        {
            var recorder = new RecordingGitCommandExecutor();
            var payload = new byte[] { 0, 255, 128 };
            recorder.BinaryOutputs["cat-file"] = payload;
            var request = await RunPinnedAsync(bare, async repo =>
            {
                Assert.Equal(payload, await repo.Objects.ReadFileBytesAsync("HEAD", "file"));
            }, recorder);

            Assert.Equal(new[] { "cat-file", "blob", "HEAD:file" }, request.Arguments);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StreamCopy_PinsRepository(bool bare)
        {
            using var destination = new MemoryStream();
            var recorder = new RecordingGitCommandExecutor(stdout: "content");
            await RunPinnedAsync(bare, repo => repo.Objects.CopyFileToStreamAsync("HEAD", "file", destination), recorder);
            Assert.Equal(Encoding.UTF8.GetBytes("content"), destination.ToArray());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StreamingRead_PinsRepositoryAndPassesBatchInput(bool bare)
        {
            var recorder = new RecordingGitCommandExecutor.Streaming();
            recorder.BinaryOutputs["cat-file"] = Encoding.ASCII.GetBytes(new string('a', 40) + " blob 1\nx\n");
            var request = await RunPinnedAsync(bare, async repo =>
            {
                var bytes = await repo.Objects.ReadFileBytesAsync("HEAD", "file");
                Assert.Equal(new byte[] { (byte)'x' }, bytes);
            }, recorder);

            Assert.Same(recorder.LastOutputRead, request);
            Assert.Equal(new[] { "cat-file", "--batch", "--buffer" }, request.Arguments);
            Assert.Equal("HEAD:file\n", request.StandardInput);
        }

        private static async Task<GitCommandRequest> RunPinnedAsync(bool bare, Func<GitRepository, Task> execute,
            RecordingGitCommandExecutor? recorder = null)
        {
            using var temp = new Integration.TempDirectory();
            recorder ??= new RecordingGitCommandExecutor();
            var options = new GitRepositoryOptions { CommandExecutor = recorder };
            var repo = await GitRepository.InitAsync(temp.Path, new InitOptions { IsBare = bare }, options);
            recorder.TakeRequests();

            await execute(repo);

            var request = Assert.Single(recorder.Requests);
            AssertPinnedRequest(request, temp.Path, bare);
            return request;
        }

        private static void AssertPinnedRequest(GitCommandRequest request, string root, bool bare)
        {
            Assert.Equal(root, request.WorkingDirectory);
            var env = request.EnvironmentVariables!;
            Assert.Equal(bare ? root : Path.Combine(root, ".git"), env["GIT_DIR"]);
            Assert.Equal(bare ? null : root, env["GIT_WORK_TREE"]);
            Assert.Null(env["GIT_COMMON_DIR"]);
            Assert.Null(env["GIT_IMPLICIT_WORK_TREE"]);
            Assert.Null(env["GIT_INDEX_FILE"]);
            Assert.Null(env["GIT_OBJECT_DIRECTORY"]);
            Assert.Null(env["GIT_ALTERNATE_OBJECT_DIRECTORIES"]);
            Assert.Null(env["GIT_SHALLOW_FILE"]);
            Assert.Null(env["GIT_GRAFT_FILE"]);
            Assert.Null(env["GIT_PREFIX"]);
            Assert.Null(env["GIT_CONFIG"]);
            Assert.Null(env["GIT_LITERAL_PATHSPECS"]);
            Assert.Null(env["GIT_GLOB_PATHSPECS"]);
            Assert.Null(env["GIT_NOGLOB_PATHSPECS"]);
            Assert.Null(env["GIT_ICASE_PATHSPECS"]);
        }

        [Fact]
        public async Task RawEmptyArguments_AreRejectedBeforeExecution()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            await Assert.ThrowsAsync<ArgumentException>(() => repo.ExecuteRawAsync(Array.Empty<string>()));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task ExecuteRawAsync_ForwardsArgumentsAndThrowFlag()
        {
            var recorder = new RecordingGitCommandExecutor(exitCode: 42, stdout: "out", stderr: "err");
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            var result = await repo.ExecuteRawAsync(new[] { "version" }, throwOnNonZeroExitCode: false);

            Assert.Equal(42, result.ExitCode);
            Assert.Equal("out", result.StandardOutput);
            Assert.Equal("err", result.StandardError);
            var req = Assert.Single(recorder.Requests);
            Assert.False(req.ThrowOnNonZeroExitCode);
            Assert.Equal(new[] { "version" }, req.Arguments);
        }
    }
}
