using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Credentials;
using GitWrapper.Execution;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class CommandArgumentBuilderTests
    {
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
        public async Task FetchAsync_BuildsAllOptionFlags()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = new GitRepository(temp.Path, new GitRepositoryOptions { CommandExecutor = recorder });

            await repo.Network.FetchAsync(
                "upstream",
                new FetchOptions
                {
                    Prune = true,
                    FetchTags = true,
                    Depth = 5,
                    RefSpecs = new[] { "refs/heads/main:refs/remotes/upstream/main" }
                });

            var req = Assert.Single(recorder.Requests);
            Assert.Equal(
                new[] { "fetch", "--prune", "--tags", "--depth=5", "upstream", "refs/heads/main:refs/remotes/upstream/main" },
                req.Arguments);

            recorder.Requests.Clear();
            await repo.Network.FetchAsync(null, new FetchOptions { AllRemotes = true });
            Assert.Equal(new[] { "fetch", "--all" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task PullAsync_BuildsRebasePruneAndFastForwardFlags()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: "Already up to date.\n");
            using var temp = new Integration.TempDirectory();
            var repo = new GitRepository(temp.Path, new GitRepositoryOptions { CommandExecutor = recorder });

            await repo.Network.PullAsync(
                "origin",
                "main",
                options: new PullOptions
                {
                    Rebase = true,
                    Prune = true,
                    FastForwardStrategy = FastForwardStrategy.FastForwardOnly
                });

            Assert.True(recorder.Requests.Count >= 1);
            Assert.Equal(
                new[] { "pull", "--rebase", "--prune", "--ff-only", "origin", "main" },
                recorder.Requests[0].Arguments);
        }

        [Fact]
        public async Task PushAsync_BuildsForceWithLeaseSetUpstreamTagsAndDeleteFlags()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = new GitRepository(temp.Path, new GitRepositoryOptions { CommandExecutor = recorder });

            await repo.Network.PushAsync(
                "origin",
                "feature/x",
                new PushOptions
                {
                    ForceWithLease = true,
                    SetUpstream = true,
                    PushTags = true
                });

            Assert.Equal(
                new[] { "push", "--force-with-lease", "--set-upstream", "--tags", "origin", "feature/x" },
                Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Network.PushAsync(
                "origin",
                "old-branch",
                new PushOptions { Force = true, Delete = true });

            Assert.Equal(
                new[] { "push", "--force", "--delete", "origin", "old-branch" },
                Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task ExecuteRawAsync_ForwardsArgumentsAndThrowFlag()
        {
            var recorder = new RecordingGitCommandExecutor(exitCode: 42, stdout: "out", stderr: "err");
            using var temp = new Integration.TempDirectory();
            var repo = new GitRepository(temp.Path, new GitRepositoryOptions { CommandExecutor = recorder });

            var result = await repo.ExecuteRawAsync(new[] { "version" }, throwOnNonZeroExitCode: false);

            Assert.Equal(42, result.ExitCode);
            Assert.Equal("out", result.StandardOutput);
            Assert.Equal("err", result.StandardError);
            var req = Assert.Single(recorder.Requests);
            Assert.False(req.ThrowOnNonZeroExitCode);
            Assert.Equal(new[] { "version" }, req.Arguments);
        }

        private sealed class RecordingGitCommandExecutor : IGitCommandExecutor
        {
            private readonly int _exitCode;
            private readonly string _stdout;
            private readonly string _stderr;

            public List<GitCommandRequest> Requests { get; } = new();

            public RecordingGitCommandExecutor(int exitCode = 0, string stdout = "", string stderr = "")
            {
                _exitCode = exitCode;
                _stdout = stdout;
                _stderr = stderr;
            }

            public Task<GitCommandResult> ExecuteAsync(
                GitCommandRequest request,
                CancellationToken cancellationToken = default)
            {
                Requests.Add(request);
                return Task.FromResult(new GitCommandResult(_exitCode, _stdout, _stderr, TimeSpan.Zero));
            }
        }
    }
}
