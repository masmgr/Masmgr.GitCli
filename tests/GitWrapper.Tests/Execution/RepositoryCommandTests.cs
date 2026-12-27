using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Credentials;
using GitWrapper.Execution;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class RepositoryCommandTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task OpenFrom_PinsGitDirectoryAndOnlyTheReportedWorktree(bool bare)
        {
            using var temp = new Integration.TempDirectory();
            var workTree = Path.Combine(temp.Path, "actual");
            var recorder = new RecordingGitCommandExecutor(stdout: bare ? ".git\ntrue\n" : $".git\nfalse\n{workTree}\n");
            var options = new GitRepositoryOptions { CommandExecutor = recorder };
            var repo = await GitRepository.OpenFromAsync(temp.Path, options);
            var discovery = Assert.Single(recorder.TakeRequests());
            Assert.Equal(new[] { "rev-parse", "--git-dir", "--is-bare-repository", "--show-cdup" }, discovery.Arguments);
            Assert.Null(discovery.EnvironmentVariables!["GIT_DIR"]);
            Assert.Null(discovery.EnvironmentVariables["GIT_WORK_TREE"]);

            await repo.ExecuteRawAsync(new[] { "status" });
            var request = Assert.Single(recorder.Requests);
            var gitDir = Path.Combine(temp.Path, ".git");
            Assert.Equal(bare ? gitDir : workTree, request.WorkingDirectory);
            Assert.Equal(gitDir, request.EnvironmentVariables!["GIT_DIR"]);
            Assert.Equal(bare ? null : workTree, request.EnvironmentVariables["GIT_WORK_TREE"]);
        }

        [Fact]
        public async Task OpenFrom_KeepsExecutorAndCredentialsSelectedBeforeDiscovery()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var credentials = new UsernamePasswordCredentials("alice", "unused");
            var options = new GitRepositoryOptions { CommandExecutor = recorder, DefaultCredentials = credentials };
            recorder.Respond = _ =>
            {
                options.CommandExecutor = new RecordingGitCommandExecutor();
                options.DefaultCredentials = null;
                recorder.Respond = null;
                return new GitCommandResult(0, ".git\nfalse\n\n", "", TimeSpan.Zero);
            };

            var repo = await GitRepository.OpenFromAsync(temp.Path, options);
            await repo.Network.ListReferencesAsync("origin");

            Assert.Null(recorder.SingleRequest("rev-parse").Credentials);
            Assert.Same(credentials, recorder.SingleRequest("ls-remote").Credentials);
        }

        [Theory]
        [InlineData("fatal: not a git repository (or any of the parent directories): .git")]
        [InlineData("fatal: not a git repository (or any parent up to mount point /mnt)")]
        public async Task Discovery_ReturnsNullWhenNoParentIsARepository(string diagnostic)
        {
            using var temp = new Integration.TempDirectory();
            var options = new GitRepositoryOptions { CommandExecutor = new RecordingGitCommandExecutor(128, stderr: diagnostic) };
            Assert.Null(await GitRepository.DiscoverAsync(temp.Path, options));
        }

        [Theory]
        [InlineData("")]
        [InlineData(" \n")]
        [InlineData(".git\nextra\n")]
        [InlineData(".git\r\n\r\n")]
        [InlineData(".git\0other\n")]
        public async Task Discovery_RejectsMalformedDirectoryOutput(string output)
        {
            using var temp = new Integration.TempDirectory();
            Directory.CreateDirectory(Path.Combine(temp.Path, ".git"));
            var recorder = new RecordingGitCommandExecutor(stdout: output);
            var options = new GitRepositoryOptions { CommandExecutor = recorder };

            await Assert.ThrowsAsync<InvalidDataException>(() => GitRepository.DiscoverAsync(temp.Path, options));
            await Assert.ThrowsAsync<InvalidDataException>(() => GitRepository.IsInsideRepositoryAsync(temp.Path, options));
            await Assert.ThrowsAsync<InvalidDataException>(() => GitRepository.IsValidAsync(temp.Path, options));
            Assert.All(recorder.Requests, request => Assert.Equal(new[] { "rev-parse", "--git-dir" }, request.Arguments));
        }

        [Theory]
        [InlineData(".git\nunexpected\nHEAD\n")]
        [InlineData("\nfalse\nHEAD\n")]
        [InlineData(".git\nfalse\n")]
        [InlineData(".git\nfalse\nHEAD\nextra\n")]
        public async Task GetInfo_RejectsMalformedMetadataBeforeLookingUpWorktree(string output)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: output);
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAsync<InvalidDataException>(() => repo.GetInfoAsync());

            Assert.Equal(new[] { "rev-parse", "--git-dir", "--is-bare-repository", "--symbolic-full-name", "--verify", "--quiet", "HEAD" },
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
            var recorder = new RecordingGitCommandExecutor(stdout: ".git\nfalse\nHEAD\n");
            recorder.Respond = request => request.Arguments[1] == "--show-toplevel"
                ? new GitCommandResult(0, topLevel, "", TimeSpan.Zero)
                : null;
            await Assert.ThrowsAsync<InvalidDataException>(() => recorder.CreateRepository(temp.Path).GetInfoAsync());
        }

        [Fact]
        public async Task Discovery_PropagatesAnInvalidExplicitGitDirectory()
        {
            using var temp = new Integration.TempDirectory();
            const string diagnostic = "fatal: not a git repository: /invalid";
            var options = new GitRepositoryOptions { CommandExecutor = new RecordingGitCommandExecutor(128, stderr: diagnostic) };
            var error = await Assert.ThrowsAsync<Exceptions.RepositoryNotFoundException>(() => GitRepository.DiscoverAsync(temp.Path, options));
            Assert.Equal(diagnostic, error.StandardError);
        }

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
        public async Task CloneAsync_BuildsExpectedArgumentsAndPassesCredentials()
        {
            var recorder = new RecordingGitCommandExecutor();
            var creds = new UsernamePasswordCredentials("alice", "secret");
            var repoOpts = new GitRepositoryOptions { CommandExecutor = recorder };

            using var temp = new Integration.TempDirectory();
            var repo = await GitRepository.CloneAsync(
                "https://example.com/org/repo.git",
                temp.Path,
                new CloneOptions
                {
                    IsBare = true,
                    BranchName = "develop",
                    RecurseSubmodules = true,
                    Depth = 1,
                    SingleBranch = true,
                    Credentials = creds
                },
                repoOpts);

            Assert.NotNull(repo);
            var req = Assert.Single(recorder.Requests);
            Assert.Equal(
                new[]
                {
                    "clone", "--bare", "--branch", "develop",
                    "--recurse-submodules", "--depth=1", "--single-branch",
                    "--", "https://example.com/org/repo.git", temp.Path
                },
                req.Arguments);
            Assert.Same(creds, req.Credentials);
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

        [Fact]
        public async Task DiscoveryAndStatus_UseExactDirectoryAndCompatibleFlags()
        {
            using var temp = new Integration.TempDirectory();
            Directory.CreateDirectory(Path.Combine(temp.Path, ".git"));
            var recorder = new RecordingGitCommandExecutor(stdout: ".git\n");
            var options = new GitRepositoryOptions { CommandExecutor = recorder };
            Assert.True(await GitRepository.IsValidAsync(temp.Path, options));
            Assert.Equal(new[] { "rev-parse", "--git-dir" }, recorder.SingleRequest("rev-parse").Arguments);
            var repo = recorder.CreateRepository(temp.Path);
            await repo.RetrieveStatusAsync(new StatusOptions { IncludeUntracked = false, IncludeIgnored = true });
            var args = recorder.SingleRequest("status").Arguments;
            Assert.Contains("--untracked-files=all", args);
            Assert.Contains("--ignored=matching", args);
        }

        [Fact]
        public async Task Snapshot_UsesKnownHeadStateForAmbiguousStatusHeader()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var id = new string('a', 40);
            var status = $"# branch.oid {id}\0# branch.head (detached)\0";
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, ".git\nfalse\nrefs/heads/(detached)\n", "", TimeSpan.Zero);
            recorder.Respond = request => request.Arguments.Count > 1 && request.Arguments[1] == "--show-toplevel"
                ? new GitCommandResult(0, temp.Path, "", TimeSpan.Zero)
                : null;
            recorder.CommandResults["status"] = new GitCommandResult(0, status, "", TimeSpan.Zero);

            var snapshot = await recorder.CreateRepository(temp.Path).GetSnapshotAsync();
            Assert.False(snapshot.Info.IsHeadDetached);
            Assert.Equal("(detached)", snapshot.Status!.BranchName);
            Assert.Equal("refs/heads/(detached)", snapshot.Head!.CanonicalName);
            Assert.Collection(recorder.Requests,
                request => Assert.Equal("rev-parse", request.CommandName()),
                request => Assert.Equal("rev-parse", request.CommandName()),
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

        [Theory]
        [InlineData("git version 2.22.9", false)]
        [InlineData("git version 2.23.0.windows.1", true)]
        [InlineData("git version 3.0.0", true)]
        public async Task Environment_ProbesOnceWithoutRepositoryOrCredentials(string version, bool supported)
        {
            var recorder = new RecordingGitCommandExecutor(stdout: version);
            var options = new GitRepositoryOptions
            {
                CommandExecutor = recorder,
                DefaultCredentials = new UsernamePasswordCredentials("test", "unused")
            };
            var info = await GitEnvironment.GetInfoAsync(options);
            Assert.Null(info.ExecutablePath);
            Assert.Equal(supported, info.IsSupported);
            var request = Assert.Single(recorder.Requests);
            Assert.Equal(new[] { "--version" }, request.Arguments);
            Assert.Null(request.WorkingDirectory);
            Assert.Null(request.Credentials);
            Assert.True(GitEnvironment.IsAvailable(options));
        }

        [Fact]
        public async Task Environment_DistinguishesFailuresAndPropagatesCancellation()
        {
            var options = new GitRepositoryOptions { CommandExecutor = new RecordingGitCommandExecutor(stdout: "unknown") };
            Assert.False(await GitEnvironment.IsAvailableAsync(options));
            Assert.Throws<FormatException>(() => GitEnvironment.GetInfo(options));
            var failed = new RecordingGitCommandExecutor(exitCode: 42, stderr: "failed");
            options.CommandExecutor = failed;
            var error = await Assert.ThrowsAsync<Exceptions.GitException>(() => GitEnvironment.GetInfoAsync(options));
            Assert.Equal(42, error.ExitCode);
            Assert.False(GitEnvironment.IsAvailable(options));
            Assert.Equal(2, failed.TakeRequests().Count);

            var token = new CancellationToken(true);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GitEnvironment.IsAvailableAsync(options, token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GitEnvironment.GetInfoAsync(options, token));
            Assert.Empty(failed.Requests);
        }
    }
}
