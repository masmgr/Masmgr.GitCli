using System;
using System.Linq;
using System.Threading.Tasks;
using GitWrapper.Credentials;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Operations;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class NetworkCommandTests
    {
        [Fact]
        public void TrackingPush_FreezesOptionsAndKeepsTargetsIndependent()
        {
            var options = new PushOptions { ForceWithLease = true, SetUpstream = true };
            var buildPush = NetworkArguments.PrepareTrackingPush(options);
            options.ForceWithLease = false;
            options.Delete = true;

            var first = buildPush(new TrackingTarget("refs/heads/local", "team", "refs/heads/published"));
            var second = buildPush(new TrackingTarget("refs/heads/other", "--remote", "refs/heads/other"));
            Assert.Equal(new[] { "push", "--force-with-lease", "--set-upstream", "--", "team", "refs/heads/local:refs/heads/published" }, first);
            Assert.Equal(new[] { "push", "--force-with-lease", "--set-upstream", "--", "--remote", "refs/heads/other:refs/heads/other" }, second);
        }

        [Fact]
        public async Task PullCurrent_RejectsUnknownStrategyBeforeBranchLookup()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var network = recorder.CreateRepository(temp.Path).Network;
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => network.PullCurrentBranchAsync(
                options: new PullOptions { FastForwardStrategy = (FastForwardStrategy)42 }));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task PushCurrent_RejectsDeletionBeforeBranchLookup()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var network = recorder.CreateRepository(temp.Path).Network;
            await Assert.ThrowsAsync<ArgumentException>(() => network.PushCurrentBranchAsync(options: new PushOptions { Delete = true }));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task PullCurrent_CapturesOptionsBeforeLookupAndScopesCredentialsToPull()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            var credentials = new UsernamePasswordCredentials("user", "token");
            var options = new PullOptions
            {
                Prune = true,
                FastForwardStrategy = FastForwardStrategy.FastForwardOnly,
                Credentials = credentials
            };
            recorder.Respond = request =>
            {
                if (request.CommandName() != "for-each-ref")
                {
                    return null;
                }

                options.Prune = false;
                options.Credentials = null;
                return new GitCommandResult(0, "refs/heads/local\tteam\trefs/heads/shared\n", "", TimeSpan.Zero);
            };

            await recorder.CreateRepository(temp.Path).Network.PullCurrentBranchAsync(options: options);

            var pull = recorder.SingleRequest("pull");
            Assert.Equal(new[] { "pull", "--prune", "--ff-only", "--", "team", "refs/heads/shared" }, pull.Arguments);
            Assert.Same(credentials, pull.Credentials);
            Assert.Single(recorder.Requests, request => request.Credentials != null);
        }

        [Fact]
        public async Task FetchAsync_CombinesPruneTagsDepthAndRefspec()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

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
                new[] { "fetch", "--prune", "--tags", "--depth=5", "--", "upstream", "refs/heads/main:refs/remotes/upstream/main" },
                req.Arguments);
        }

        [Fact]
        public async Task FetchAsync_FetchesAllRemotesWithoutANamedRemote()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Network.FetchAsync(null, new FetchOptions { AllRemotes = true });
            Assert.Equal(new[] { "fetch", "--all" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task PullAsync_DoesNotTreatRemoteNameAsRebaseFlag()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var previous = new string('a', 40);
            var merged = new string('b', 40);
            var fetched = new string('c', 40);
            recorder.Respond = request =>
            {
                if (request.CommandName() is not ("rev-parse" or "show-ref"))
                {
                    return null;
                }
                var head = recorder.Requests.Any(r => r.CommandName() == "pull") ? merged : previous;
                var id = request.Arguments.Contains("FETCH_HEAD^{commit}") ? fetched : head;
                return new GitCommandResult(0, id, "", TimeSpan.Zero);
            };

            var result = await recorder.CreateRepository(temp.Path).Network.PullAsync("--rebase", "main");
            Assert.Equal(MergeStatus.NonFastForward, result.Status);
            Assert.Equal(new[] { "pull", "--", "--rebase", "main" }, recorder.SingleRequest("pull").Arguments);
            var ancestry = recorder.SingleRequest("merge-base");
            Assert.Equal(new[] { "merge-base", "--is-ancestor", previous, merged }, ancestry.Arguments);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Pull_ReportsUnmergedFilesEvenOnSuccessfulExit(bool rebase)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            recorder.CommandResults["show-ref"] = new GitCommandResult(0, new string('a', 40), "", TimeSpan.Zero);
            recorder.CommandResults["diff"] = new GitCommandResult(0, "a b\0line\nbreak\0", "", TimeSpan.Zero);
            var result = await recorder.CreateRepository(temp.Path).Network.PullAsync(options: new PullOptions { Rebase = rebase });

            Assert.Equal(MergeStatus.Conflicts, result.Status);
            Assert.Equal(new[] { "a b", "line\nbreak" }, result.ConflictedFiles);
            Assert.Null(result.CommitId);
            Assert.NotNull(result.ResultingHeadId);
            Assert.DoesNotContain(recorder.Requests, request => request.CommandName() == "merge-base");
        }

        [Fact]
        public async Task PullAsync_CombinesRebaseAndPruneAndChecksTheIndex()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Network.PullAsync(
                "origin",
                "main",
                options: new PullOptions
                {
                    Rebase = true,
                    Prune = true
                });

            Assert.Equal(new[] { "ls-files", "--unmerged", "-z" }, recorder.SingleRequest("ls-files").Arguments);
            Assert.Equal(
                new[] { "pull", "--rebase", "--prune", "--", "origin", "main" },
                recorder.SingleRequest("pull").Arguments);
        }

        [Fact]
        public async Task PullAsync_UsesFastForwardOnlyWithoutAnExplicitRemote()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Network.PullAsync(options: new PullOptions { FastForwardStrategy = FastForwardStrategy.FastForwardOnly });
            Assert.Equal(new[] { "pull", "--ff-only" }, recorder.SingleRequest("pull").Arguments);
        }

        [Fact]
        public async Task PushAsync_CombinesForceWithLeaseUpstreamAndTags()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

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
                new[] { "push", "--force-with-lease", "--set-upstream", "--tags", "--", "origin", "feature/x" },
                Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task PushAsync_DeletesRemoteBranchWithForce()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Network.PushAsync(
                "origin",
                "old-branch",
                new PushOptions { Force = true, Delete = true });

            Assert.Equal(
                new[] { "push", "--force", "--delete", "--", "origin", "old-branch" },
                Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task PushCurrent_UsesTheTrackedRemoteAndBranch()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            var repo = recorder.CreateRepository(temp.Path);

            recorder.CommandResults["for-each-ref"] = new GitCommandResult(0, "refs/heads/topic\tteam\trefs/heads/shared\n", "", TimeSpan.Zero);

            await repo.Network.PushCurrentBranchAsync();
            Assert.Equal(new[] { "push", "--", "team", "refs/heads/topic:refs/heads/shared" }, recorder.SingleRequest("push").Arguments);
        }

        [Fact]
        public void FetchAll_PreservesCallerOptions()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var options = new FetchOptions { Prune = true };
            repo.Network.FetchAll(options);
            Assert.False(options.AllRemotes);
            Assert.Equal(new[] { "fetch", "--prune", "--all" }, recorder.SingleRequest("fetch").Arguments);
        }

        [Fact]
        public async Task PullAsync_RequiresARemoteForAnExplicitBranch()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var network = recorder.CreateRepository(temp.Path).Network;
            await Assert.ThrowsAsync<ArgumentException>(() => network.PullAsync(branchName: "topic"));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public void Pull_RejectsBlankBranch() =>
            AssertRejected<ArgumentException>(network => network.Pull("origin", " "));

        [Fact]
        public void Pull_RejectsRebaseWithFastForwardOnly() =>
            AssertRejected<ArgumentException>(network => network.Pull(options: new PullOptions
            {
                Rebase = true,
                FastForwardStrategy = FastForwardStrategy.FastForwardOnly
            }));

        [Fact]
        public void Pull_RejectsUnknownFastForwardStrategy() =>
            AssertRejected<ArgumentOutOfRangeException>(network =>
                network.Pull(options: new PullOptions { FastForwardStrategy = (FastForwardStrategy)42 }));

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Fetch_RequiresASingleRemoteForRefspecs(bool allRemotes) =>
            AssertRejected<ArgumentException>(network => network.Fetch(null,
                new FetchOptions { AllRemotes = allRemotes, RefSpecs = new[] { "refs/heads/main" } }));

        [Fact]
        public void Fetch_RejectsNamedRemoteWithAllRemotes() =>
            AssertRejected<ArgumentException>(network => network.Fetch("upstream", new FetchOptions { AllRemotes = true }));

        [Fact]
        public void Fetch_RejectsZeroDepth() =>
            AssertRejected<ArgumentOutOfRangeException>(network => network.Fetch("origin", new FetchOptions { Depth = 0 }));

        [Fact]
        public void Push_RejectsConflictingForceOptions() =>
            AssertRejected<ArgumentException>(network => network.Push(options: new PushOptions { Force = true, ForceWithLease = true }));

        [Fact]
        public void PushCurrent_RejectsSynchronousDeletionBeforeBranchLookup() =>
            AssertRejected<ArgumentException>(network => network.PushCurrentBranch(options: new PushOptions { Delete = true }));

        [Theory]
        [InlineData(null, false, false)]
        [InlineData("source:target", false, false)]
        [InlineData("topic", true, false)]
        [InlineData("topic", false, true)]
        public void Push_RejectsInvalidDeletion(string? refSpec, bool pushTags, bool setUpstream) =>
            AssertRejected<ArgumentException>(network => network.Push("origin", refSpec,
                new PushOptions { Delete = true, PushTags = pushTags, SetUpstream = setUpstream }));

        private static void AssertRejected<TException>(Action<NetworkOperations> execute) where TException : ArgumentException
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var network = recorder.CreateRepository(temp.Path).Network;

            Assert.Throws<TException>(() => execute(network));
            Assert.Empty(recorder.Requests);
        }
    }
}
