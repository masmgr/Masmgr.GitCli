using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class StashIntegrationTests
    {
        [Fact]
        public async Task Stash_MessageContainingNoChangesTextStillReturnsCreatedEntry()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            File.WriteAllText(Path.Combine(temp.Path, "file"), "content");
            await repo.StageAllAsync();
            var created = await repo.Stashes.AddAsync("No local changes to save");
            Assert.NotNull(created);
            Assert.Equal(created.Id, Assert.Single(await repo.Stashes.ListAsync()).Id);
            Assert.Null(await repo.Stashes.AddAsync());
        }

        [Fact]
        public async Task Stash_IncludesUntrackedFilesAndSupportsApplyRemoveAndClear()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });

            Assert.Null(await repo.Stashes.AddAsync("nothing"));

            File.WriteAllText(Path.Combine(temp.Path, "untracked-stash.txt"), "u\n");
            var st1 = await repo.Stashes.AddAsync("with untracked", new StashOptions { IncludeUntracked = true });
            Assert.NotNull(st1);
            Assert.False(File.Exists(Path.Combine(temp.Path, "untracked-stash.txt")));

            await repo.Stashes.ApplyAsync(0);
            Assert.True(File.Exists(Path.Combine(temp.Path, "untracked-stash.txt")));
            Assert.Single(await repo.Stashes.ListAsync());

            await repo.Stashes.RemoveAsync(0);
            Assert.Empty(await repo.Stashes.ListAsync());

            File.WriteAllText(Path.Combine(temp.Path, "clear-me.txt"), "c\n");
            await repo.Stashes.AddAsync("to clear", new StashOptions { IncludeUntracked = true });
            await repo.Stashes.ClearAsync();
            Assert.Empty(await repo.Stashes.ListAsync());
        }

        [Fact]
        public async Task Stash_PopRestoresWorkingTreeChangesAndDropsEntry()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var filePath = Path.Combine(temp.Path, "code.cs");
            File.WriteAllText(filePath, "line1\nline2\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("C1", sig, sig);

            // Diff working tree
            File.WriteAllText(filePath, "line1\nline2-edited\nline3\n");

            var stash = await repo.Stashes.AddAsync("WIP edit");
            Assert.NotNull(stash);
            Assert.False((await repo.RetrieveStatusAsync()).IsDirty);

            var stashes = await repo.Stashes.ListAsync();
            Assert.Single(stashes);

            await repo.Stashes.PopAsync(0);
            Assert.True((await repo.RetrieveStatusAsync()).IsDirty);
            Assert.Empty(await repo.Stashes.ListAsync());
        }
    }
}
