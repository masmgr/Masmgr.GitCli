using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class BranchAndResetTests
    {
        [Fact]
        public async Task MixedReset_UnknownRevisionCannotUnstageASameNamedFile()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "topic");
            File.WriteAllText(file, "base");
            await repo.StageAsync("topic");
            var initial = await repo.CommitAsync("base");
            File.WriteAllText(file, "staged");
            await repo.StageAsync("topic");
            File.WriteAllText(file, "working");

            await Assert.ThrowsAnyAsync<GitException>(() => repo.ResetAsync(ResetMode.Mixed, "topic"));
            Assert.Equal(initial.Id, await repo.Commits.ResolveIdAsync("HEAD"));
            Assert.Equal("staged", (await repo.ExecuteRawAsync(new[] { "show", ":topic" })).StandardOutput);
            Assert.Equal("working", File.ReadAllText(file));

            await repo.Branches.AddAsync("topic");
            await repo.ResetAsync(ResetMode.Mixed, "topic");
            Assert.Empty((await repo.RetrieveStatusAsync()).AllStaged);
            Assert.Equal("working", File.ReadAllText(file));
        }

        [Fact]
        public async Task HardReset_BlankTargetPreservesStagedAndUnstagedChanges()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var file = Path.Combine(temp.Path, "keep.txt");
            File.WriteAllText(file, "staged");
            await repo.StageAsync("keep.txt");
            File.WriteAllText(file, "working");

            await Assert.ThrowsAsync<System.ArgumentException>(() => repo.ResetAsync(ResetMode.Hard, " "));
            Assert.Equal("working", File.ReadAllText(file));
            Assert.Equal("staged", (await repo.ExecuteRawAsync(new[] { "show", ":keep.txt" })).StandardOutput);
        }

        [Fact]
        public async Task BranchRename_PreservesTipAndAllowsNormalRemoval()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var initial = await CommitSharedFileAsync(repo, "base\n", "Base");
            await repo.Branches.AddAsync("topic");

            var renamed = await repo.Branches.RenameAsync("topic", "renamed");
            Assert.Equal("renamed", renamed.FriendlyName);
            Assert.Equal(initial.Id, renamed.TipId);
            Assert.Null(await repo.Branches.GetAsync("topic"));

            await repo.Branches.RemoveAsync("renamed");
            Assert.Null(await repo.Branches.GetAsync("renamed"));
        }

        [Fact]
        public async Task BranchRemoval_RequiresForceForUnmergedChanges()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await CommitSharedFileAsync(repo, "base\n", "Base");
            await repo.CheckoutAsync("topic", new CheckoutOptions { CreateBranch = true });
            var unmerged = await CommitSharedFileAsync(repo, "topic\n", "Topic edit");
            await repo.CheckoutAsync("main");

            await Assert.ThrowsAnyAsync<GitException>(() => repo.Branches.RemoveAsync("topic"));
            Assert.Equal(unmerged.Id, (await repo.Branches.GetAsync("topic"))?.TipId);

            await repo.Branches.RemoveAsync("topic", force: true);
            Assert.Null(await repo.Branches.GetAsync("topic"));
        }

        [Fact]
        public async Task Merge_NoFastForwardCreatesTwoParentCommitOnlyOnce()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var initial = await CommitSharedFileAsync(repo, "base\n", "Base");
            await repo.CheckoutAsync("topic", new CheckoutOptions { CreateBranch = true });
            var topic = await CommitSharedFileAsync(repo, "topic\n", "Topic edit");
            await repo.CheckoutAsync("main");

            var result = await repo.MergeAsync("topic", TempDirectory.DefaultSignature, new MergeOptions
            {
                FastForwardStrategy = FastForwardStrategy.NoFastForward,
                Message = "Merge topic"
            });
            Assert.Equal(MergeStatus.NonFastForward, result.Status);
            var merge = await repo.Commits.LookupAsync("HEAD");
            Assert.NotNull(merge);
            Assert.Equal(new[] { initial.Id, topic.Id }, merge.Parents);

            var repeated = await repo.MergeAsync("topic", TempDirectory.DefaultSignature);
            Assert.Equal(MergeStatus.UpToDate, repeated.Status);
            Assert.Equal(merge.Id, await repo.Commits.ResolveIdAsync("HEAD"));
        }

        [Fact]
        public async Task Merge_FastForwardOnlyRejectsDivergenceWithoutMovingHead()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var initial = await CommitSharedFileAsync(repo, "base\n", "Base");
            var main = await CommitSharedFileAsync(repo, "main\n", "Main edit");
            await repo.Branches.AddAsync("topic", initial.Sha);
            await repo.CheckoutAsync("topic");
            await CommitSharedFileAsync(repo, "topic\n", "Topic edit");
            await repo.CheckoutAsync("main");

            var options = new MergeOptions { FastForwardStrategy = FastForwardStrategy.FastForwardOnly };
            await Assert.ThrowsAsync<NonFastForwardException>(() =>
                repo.MergeAsync("topic", TempDirectory.DefaultSignature, options));
            Assert.Equal(main.Id, await repo.Commits.ResolveIdAsync("HEAD"));
        }

        [Fact]
        public async Task Reset_SoftKeepsTheIndexAndMixedPreservesOnlyWorkingTreeChanges()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var file = Path.Combine(temp.Path, "file.txt");
            File.WriteAllText(file, "v1\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("C1", sig, sig);

            // Reset Soft keeps changes staged; Reset Mixed unstages but keeps working tree
            File.WriteAllText(file, "v2\n");
            await repo.StageAllAsync();
            var beforeReset = await repo.Commits.LookupAsync("HEAD");
            await repo.CommitAsync("C_to_reset", sig, sig);

            await repo.ResetAsync(ResetMode.Soft, beforeReset!.Sha);
            Assert.Contains((await repo.RetrieveStatusAsync()).Staged, e => e.FilePath == "file.txt");

            await repo.CommitAsync("C_to_reset_mixed", sig, sig);
            await repo.ResetAsync(ResetMode.Mixed, beforeReset.Sha);
            var afterMixed = await repo.RetrieveStatusAsync();
            Assert.Empty(afterMixed.Staged);
            Assert.Contains(afterMixed.Modified, e => e.FilePath == "file.txt");
        }

        [Fact]
        public async Task Merge_FastForwardReportsFeatureCommit()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await CommitSharedFileAsync(repo, "base\n", "Base");
            await repo.CheckoutAsync("feature/ff", new CheckoutOptions { CreateBranch = true });
            var feature = await CommitSharedFileAsync(repo, "base\nff-change\n", "FF commit");

            await repo.CheckoutAsync("main");
            var result = await repo.MergeAsync("feature/ff", TempDirectory.DefaultSignature);
            Assert.Equal(MergeStatus.FastForward, result.Status);
            Assert.Equal(feature.Id, result.CommitId);
        }

        [Fact]
        public async Task Merge_ConflictPreservesHeadAndAbortRestoresCleanTree()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await CommitSharedFileAsync(repo, "base\n", "Base");
            await repo.Branches.AddAsync("feature/conflict");
            var main = await CommitSharedFileAsync(repo, "main-side\n", "Main edit");
            await repo.CheckoutAsync("feature/conflict");
            await CommitSharedFileAsync(repo, "feature-side\n", "Feature edit");

            await repo.CheckoutAsync("main");
            var result = await repo.MergeAsync("feature/conflict", TempDirectory.DefaultSignature);
            Assert.Equal(MergeStatus.Conflicts, result.Status);
            Assert.True(result.HasConflicts);
            Assert.False(result.RequiresCommit);
            Assert.Equal(main.Id, result.PreviousHeadId);
            Assert.Equal(result.PreviousHeadId, result.ResultingHeadId);
            Assert.Null(result.CommitId);
            Assert.Contains("shared.txt", result.ConflictedFiles);

            await repo.AbortMergeAsync();
            Assert.False((await repo.RetrieveStatusAsync()).IsDirty);
            Assert.Equal(main.Id, (await repo.GetHeadAsync())?.TipId);
        }

        [Fact]
        public async Task HardReset_RestoresTargetCommitAndWorkingTree()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var initial = await CommitSharedFileAsync(repo, "base\n", "Base");
            await CommitSharedFileAsync(repo, "main-side\n", "Main edit");

            await repo.ResetAsync(ResetMode.Hard, initial.Sha);
            Assert.Equal(initial.Id, (await repo.GetHeadAsync())?.TipId);
            Assert.Equal("base", File.ReadAllText(Path.Combine(temp.Path, "shared.txt")).Trim());
        }

        private static async Task<Commit> CommitSharedFileAsync(GitRepository repo, string contents, string message)
        {
            File.WriteAllText(Path.Combine(repo.WorkingDirectory, "shared.txt"), contents);
            await repo.StageAllAsync();
            var sig = TempDirectory.DefaultSignature;
            return await repo.CommitAsync(message, sig, sig);
        }
    }
}
