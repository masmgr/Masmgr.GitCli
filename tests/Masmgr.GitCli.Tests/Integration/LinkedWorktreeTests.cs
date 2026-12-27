using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class LinkedWorktreeTests
    {
        [Fact]
        public async Task WorktreeBeforeFirstCommit_HasBranchAndNoHeadId()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var tree = Assert.Single(await repo.Worktrees.ListAsync());
            Assert.Equal("main", tree.BranchName);
            Assert.Null(tree.HeadId);
        }

        [Fact]
        public async Task Worktree_AddListRemoveAndPruneLinkedBranch()
        {
            using var temp = new TempDirectory();
            var repoPath = Path.Combine(temp.Path, "main-repo");
            var wtPath = Path.Combine(temp.Path, "linked-wt");

            var repo = await TempDirectory.CreateInitializedRepoAsync(repoPath);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(repoPath, "app.txt"), "v1-app");
            File.WriteAllText(Path.Combine(repoPath, "other.txt"), "v1-other");
            await repo.StageAllAsync();
            await repo.CommitAsync("Initial", sig, sig);

            await repo.Worktrees.AddAsync(wtPath, "HEAD", new WorktreeAddOptions { NewBranchName = "wt-branch" });
            var worktrees = await repo.Worktrees.ListAsync();
            Assert.Equal(2, worktrees.Count);
            Assert.Contains(worktrees, w => w.BranchName == "wt-branch");

            await repo.Worktrees.RemoveAsync(wtPath);
            await repo.Worktrees.PruneAsync();
            Assert.Single(await repo.Worktrees.ListAsync());
        }
    }
}
