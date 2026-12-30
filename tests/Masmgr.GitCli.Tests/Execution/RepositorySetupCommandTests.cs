using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class RepositorySetupCommandTests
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
        public async Task IsValid_QueriesTheExactGitDirectory()
        {
            using var temp = new Integration.TempDirectory();
            Directory.CreateDirectory(Path.Combine(temp.Path, ".git"));
            var recorder = new RecordingGitCommandExecutor(stdout: ".git\n");
            var options = new GitRepositoryOptions { CommandExecutor = recorder };
            Assert.True(await GitRepository.IsValidAsync(temp.Path, options));
            Assert.Equal(new[] { "rev-parse", "--git-dir" }, recorder.SingleRequest("rev-parse").Arguments);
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
            Assert.Equal(req.Arguments[req.Arguments.Count - 2], req.Target?.Remote);
        }
    }
}
