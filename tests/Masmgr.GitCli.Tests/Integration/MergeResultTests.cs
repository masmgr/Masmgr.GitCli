using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class MergeResultTests
    {
        [Fact]
        public async Task MergeStatus_UsesCommitIdsEvenWhenFileNamesContainStatusText()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            File.WriteAllText(Path.Combine(temp.Path, "file"), "start");
            await repo.StageAllAsync();
            await repo.CommitAsync("initial", sig, sig);
            await repo.CheckoutAsync("feature", new CheckoutOptions { CreateBranch = true });
            File.WriteAllText(Path.Combine(temp.Path, "Already up to date"), "change");
            await repo.StageAllAsync();
            await repo.CommitAsync("Fast-forward", sig, sig);
            await repo.CheckoutAsync("main");
            Assert.Equal(MergeStatus.FastForward, (await repo.MergeAsync("feature", sig)).Status);
            Assert.Equal(MergeStatus.UpToDate, (await repo.MergeAsync("feature", sig)).Status);

            await repo.CheckoutAsync("feature");
            File.WriteAllText(Path.Combine(temp.Path, "Fast-forward"), "change");
            await repo.StageAllAsync();
            await repo.CommitAsync("next", sig, sig);
            await repo.CheckoutAsync("main");
            var pending = await repo.MergeAsync("feature", sig, new MergeOptions
            {
                FastForwardStrategy = FastForwardStrategy.NoFastForward,
                CommitOnSuccess = false
            });
            Assert.Equal(MergeStatus.PendingCommit, pending.Status);
            Assert.True(pending.RequiresCommit);
            Assert.Equal(pending.PreviousHeadId, pending.ResultingHeadId);
        }

        [Fact]
        public async Task NoCommitMerge_OptionLookingMessageStillRequiresCommitForIdenticalTrees()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var empty = new CommitOptions { AllowEmptyCommit = true };
            await repo.CommitAsync("base", options: empty);
            await repo.CheckoutAsync("topic", new CheckoutOptions { CreateBranch = true });
            await repo.CommitAsync("same tree", options: empty);
            await repo.CheckoutAsync("main");

            var result = await repo.MergeAsync("topic", options: new MergeOptions
            {
                CommitOnSuccess = false,
                FastForwardStrategy = FastForwardStrategy.NoFastForward,
                Message = "--squash"
            });

            Assert.True(File.Exists(Path.Combine(temp.Path, ".git", "MERGE_HEAD")));
            Assert.Equal(MergeStatus.PendingCommit, result.Status);
            Assert.True(result.RequiresCommit);
        }

        [Fact]
        public async Task ExistingConflicts_DoNotMaskBadRevisions()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "conflict.txt");
            async Task CommitTextAsync(string content)
            {
                File.WriteAllText(file, content);
                await repo.StageAllAsync();
                await repo.CommitAsync(content);
            }

            await CommitTextAsync("original");
            await repo.Branches.AddAsync("feature");
            await CommitTextAsync("main");
            await repo.CheckoutAsync("feature");
            await CommitTextAsync("feature");
            await repo.CheckoutAsync("main");

            var result = await repo.MergeAsync("feature");
            Assert.Equal(MergeStatus.Conflicts, result.Status);
            Assert.Equal("conflict.txt", Assert.Single(result.ConflictedFiles));
            var error = await Assert.ThrowsAnyAsync<GitException>(() => repo.CherryPickAsync("no-such-commit"));
            Assert.Contains("no-such-commit", error.StandardError);
            await Assert.ThrowsAnyAsync<GitException>(() => repo.RevertAsync("no-such-commit"));
            await repo.AbortMergeAsync();
        }

        [Fact]
        public async Task SquashAndNoCommit_ReportPendingChanges()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            var file = Path.Combine(temp.Path, "test");
            File.WriteAllText(file, "base");
            repo.StageAll();
            var initial = repo.Commit("base", sig, sig);
            repo.Checkout("feature", new CheckoutOptions { CreateBranch = true });
            File.WriteAllText(file, "feature");
            repo.StageAll();
            repo.Commit("feature", sig, sig);
            repo.Checkout("main");
            var squash = await repo.MergeAsync("feature", sig, new MergeOptions { Squash = true });
            Assert.Equal(MergeStatus.PendingCommit, squash.Status);
            Assert.True(squash.RequiresCommit);
            Assert.Equal(initial.Id, squash.PreviousHeadId);
            Assert.Equal(initial.Id, squash.ResultingHeadId);
            Assert.Single(repo.RetrieveStatus().Staged);
            repo.Reset(ResetMode.Hard);
            Assert.True(repo.CherryPick("feature", sig, new CherryPickOptions { NoCommit = true }).RequiresCommit);
            repo.Commit("picked", sig, sig);
            var repeated = await repo.MergeAsync("feature", sig, new MergeOptions { Squash = true });
            Assert.Equal(MergeStatus.UpToDate, repeated.Status);
            Assert.False(repeated.RequiresCommit);
            Assert.True(repo.Revert("HEAD", sig, new RevertOptions { NoCommit = true }).RequiresCommit);
        }
    }
}
