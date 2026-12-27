using System.IO;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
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
        public async Task RenamedBranch_MergesOnceAndRejectsFastForwardAfterDivergence()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var file = Path.Combine(temp.Path, "file.txt");
            File.WriteAllText(file, "v1\n");
            await repo.StageAllAsync();
            var c1 = await repo.CommitAsync("C1", sig, sig);

            // Branch Rename and Remove (normal & force)
            await repo.Branches.AddAsync("temp-branch");
            var renamed = await repo.Branches.RenameAsync("temp-branch", "renamed-branch");
            Assert.Equal("renamed-branch", renamed.FriendlyName);

            await repo.CheckoutAsync("renamed-branch");
            File.WriteAllText(Path.Combine(temp.Path, "branch-only.txt"), "data\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Branch commit", sig, sig);

            await repo.CheckoutAsync("main");
            // Non-fast-forward merge (--no-ff) creates merge commit with 2 parents
            var noFfResult = await repo.MergeAsync("renamed-branch", sig, new MergeOptions
            {
                FastForwardStrategy = FastForwardStrategy.NoFastForward,
                Message = "Merge renamed-branch"
            });
            Assert.Equal(MergeStatus.NonFastForward, noFfResult.Status);
            var mergeCommit = await repo.Commits.LookupAsync("HEAD");
            Assert.Equal(2, mergeCommit?.Parents.Count);

            // Merging already-merged branch returns UpToDate
            var upToDate = await repo.MergeAsync("renamed-branch", sig);
            Assert.Equal(MergeStatus.UpToDate, upToDate.Status);

            await repo.Branches.RemoveAsync("renamed-branch");
            Assert.Null(await repo.Branches.GetAsync("renamed-branch"));

            // Diverged branch + FastForwardOnly throws NonFastForwardException
            await repo.Branches.AddAsync("diverged", c1.Sha);
            await repo.CheckoutAsync("diverged");
            File.WriteAllText(Path.Combine(temp.Path, "div.txt"), "div\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Diverged commit", sig, sig);

            await repo.CheckoutAsync("main");
            await Assert.ThrowsAsync<NonFastForwardException>(() =>
                repo.MergeAsync("diverged", sig, new MergeOptions { FastForwardStrategy = FastForwardStrategy.FastForwardOnly }));

            // Force delete unmerged branch
            await repo.Branches.RemoveAsync("diverged", force: true);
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
        public async Task BranchMergeConflictAndReset()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var filePath = Path.Combine(temp.Path, "shared.txt");
            File.WriteAllText(filePath, "base\n");
            await repo.StageAllAsync();
            var baseCommit = await repo.CommitAsync("Base", sig, sig);

            // Fast-forward merge
            await repo.CheckoutAsync("feature/ff", new CheckoutOptions { CreateBranch = true });
            File.WriteAllText(filePath, "base\nff-change\n");
            await repo.StageAllAsync();
            var ffCommit = await repo.CommitAsync("FF commit", sig, sig);

            await repo.CheckoutAsync("main");
            var ffResult = await repo.MergeAsync("feature/ff", sig);
            Assert.Equal(MergeStatus.FastForward, ffResult.Status);
            Assert.Equal(ffCommit.Id, ffResult.CommitId);

            // Conflicting merge
            await repo.Branches.AddAsync("feature/conflict");
            File.WriteAllText(filePath, "main-side\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Main edit", sig, sig);

            await repo.CheckoutAsync("feature/conflict");
            File.WriteAllText(filePath, "feature-side\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Feature edit", sig, sig);

            await repo.CheckoutAsync("main");
            var conflictResult = await repo.MergeAsync("feature/conflict", sig);
            Assert.Equal(MergeStatus.Conflicts, conflictResult.Status);
            Assert.True(conflictResult.HasConflicts);
            Assert.False(conflictResult.RequiresCommit);
            Assert.Equal(conflictResult.PreviousHeadId, conflictResult.ResultingHeadId);
            Assert.Null(conflictResult.CommitId);
            Assert.Contains("shared.txt", conflictResult.ConflictedFiles);

            await repo.AbortMergeAsync();
            var statusAfterAbort = await repo.RetrieveStatusAsync();
            Assert.False(statusAfterAbort.IsDirty);

            // Reset Hard back to baseCommit
            await repo.ResetAsync(ResetMode.Hard, baseCommit.Sha);
            var head = await repo.GetHeadAsync();
            Assert.Equal(baseCommit.Id, head?.TipId);
            Assert.Equal("base", File.ReadAllText(filePath).Trim());
        }
    }
}
