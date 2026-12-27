using System;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;
using static Masmgr.GitCli.Tests.Execution.CommandValidation;

namespace Masmgr.GitCli.Tests.Execution
{
    public class NetworkValidationTests
    {
        [Fact]
        public Task PullCurrent_RejectsUnknownStrategyBeforeBranchLookup() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(repo => repo.Network.PullCurrentBranchAsync(
                options: new PullOptions { FastForwardStrategy = (FastForwardStrategy)42 }));

        [Fact]
        public Task PullAsync_RequiresARemoteForAnExplicitBranch() =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Network.PullAsync(branchName: "topic"));

        [Fact]
        public Task PullAsync_RejectsEmbeddedNullInBranchName() =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Network.PullAsync("origin", InvalidArgument));

        [Fact]
        public Task PullAsync_RejectsUnknownFastForwardStrategy() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.Network.PullAsync(options: new PullOptions { FastForwardStrategy = (FastForwardStrategy)42 }));

        [Fact]
        public void Pull_RejectsBlankBranch() =>
            AssertRejected<ArgumentException>(repo => repo.Network.Pull("origin", " "));

        [Fact]
        public void Pull_RejectsRebaseWithFastForwardOnly() =>
            AssertRejected<ArgumentException>(repo => repo.Network.Pull(options: new PullOptions
            {
                Rebase = true,
                FastForwardStrategy = FastForwardStrategy.FastForwardOnly
            }));

        [Fact]
        public void Pull_RejectsUnknownFastForwardStrategy() =>
            AssertRejected<ArgumentOutOfRangeException>(repo =>
                repo.Network.Pull(options: new PullOptions { FastForwardStrategy = (FastForwardStrategy)42 }));

        [Fact]
        public Task FetchAsync_RejectsEmptyRefspecs() =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Network.FetchAsync("origin", new FetchOptions { RefSpecs = Array.Empty<string>() }));

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Fetch_RequiresASingleRemoteForRefspecs(bool allRemotes) =>
            AssertRejected<ArgumentException>(repo => repo.Network.Fetch(null,
                new FetchOptions { AllRemotes = allRemotes, RefSpecs = new[] { "refs/heads/main" } }));

        [Fact]
        public void Fetch_RejectsNamedRemoteWithAllRemotes() =>
            AssertRejected<ArgumentException>(repo => repo.Network.Fetch("upstream", new FetchOptions { AllRemotes = true }));

        [Fact]
        public void Fetch_RejectsZeroDepth() =>
            AssertRejected<ArgumentOutOfRangeException>(repo => repo.Network.Fetch("origin", new FetchOptions { Depth = 0 }));

        [Fact]
        public Task PushCurrent_RejectsDeletionBeforeBranchLookup() =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Network.PushCurrentBranchAsync(options: new PushOptions { Delete = true }));

        [Fact]
        public void Push_RejectsConflictingForceOptions() =>
            AssertRejected<ArgumentException>(repo => repo.Network.Push(options: new PushOptions { Force = true, ForceWithLease = true }));

        [Fact]
        public void PushCurrent_RejectsSynchronousDeletionBeforeBranchLookup() =>
            AssertRejected<ArgumentException>(repo => repo.Network.PushCurrentBranch(options: new PushOptions { Delete = true }));

        [Theory]
        [InlineData(null, false, false)]
        [InlineData("source:target", false, false)]
        [InlineData("topic", true, false)]
        [InlineData("topic", false, true)]
        public void Push_RejectsInvalidDeletion(string? refSpec, bool pushTags, bool setUpstream) =>
            AssertRejected<ArgumentException>(repo => repo.Network.Push("origin", refSpec,
                new PushOptions { Delete = true, PushTags = pushTags, SetUpstream = setUpstream }));
    }
}
