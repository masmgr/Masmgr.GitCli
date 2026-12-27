using System;
using System.IO;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class IndexIntegrationTests
    {
        [Fact]
        public async Task CheckoutAndIndex_ProtectUnrelatedFiles()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var literal = Path.Combine(temp.Path, "a[1].txt");
            var sibling = Path.Combine(temp.Path, "a1.txt");
            File.WriteAllText(literal, "one");
            File.WriteAllText(sibling, "two");
            await repo.StageAsync("a[1].txt");
            Assert.Equal("a[1].txt", Assert.Single((await repo.RetrieveStatusAsync()).AllStaged).FilePath);
            await repo.StageAllAsync();
            await repo.UnstageAsync("a[1].txt");
            Assert.Equal("a1.txt", Assert.Single((await repo.RetrieveStatusAsync()).AllStaged).FilePath);
            await repo.StageAllAsync();
            await repo.CommitAsync("initial", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            File.WriteAllText(sibling, "edited");
            await Assert.ThrowsAnyAsync<GitException>(() => repo.CheckoutAsync("a1.txt"));
            File.WriteAllText(literal, "edited");
            await repo.CheckoutPathsAsync("HEAD", new[] { "a[1].txt" });
            Assert.Equal("one", File.ReadAllText(literal));
            Assert.Equal("edited", File.ReadAllText(sibling));
            await repo.Index.RemoveAsync(new[] { "a[1].txt" }, force: true);
            Assert.False(File.Exists(literal));
            Assert.Equal("edited", File.ReadAllText(sibling));
        }

        [Fact]
        public async Task IndexOperations_UnstageCommittedRepoStatusOptionsStageOptionsAndCachedRemove()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(temp.Path, ".gitignore"), "*.log\n");
            File.WriteAllText(Path.Combine(temp.Path, "tracked.txt"), "v1\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Initial", sig, sig);

            // Modify tracked file, stage it, then unstage via `git restore --staged` (non-unborn HEAD path)
            File.WriteAllText(Path.Combine(temp.Path, "tracked.txt"), "v2\n");
            await repo.StageAsync("tracked.txt");
            Assert.Contains((await repo.RetrieveStatusAsync()).Staged, e => e.FilePath == "tracked.txt");

            await repo.UnstageAsync("tracked.txt");
            var afterUnstage = await repo.RetrieveStatusAsync();
            Assert.Empty(afterUnstage.Staged);
            Assert.Contains(afterUnstage.Modified, e => e.FilePath == "tracked.txt");

            // StatusOptions: IncludeIgnored, IncludeUntracked=false, PathSpec
            File.WriteAllText(Path.Combine(temp.Path, "debug.log"), "ignored\n");
            File.WriteAllText(Path.Combine(temp.Path, "untracked.txt"), "new\n");

            var withIgnored = await repo.RetrieveStatusAsync(new StatusOptions { IncludeIgnored = true });
            Assert.Contains(withIgnored.Ignored, e => e.FilePath == "debug.log");

            var withoutUntracked = await repo.RetrieveStatusAsync(new StatusOptions { IncludeUntracked = false });
            Assert.Empty(withoutUntracked.Untracked);
            Assert.Contains(withoutUntracked.Modified, e => e.FilePath == "tracked.txt");

            var pathFiltered = await repo.RetrieveStatusAsync(new StatusOptions { PathSpec = new[] { "untracked.txt" } });
            Assert.Single(pathFiltered.Entries);
            Assert.Equal("untracked.txt", pathFiltered.Entries[0].FilePath);

            // StageOptions: UpdateOnly skips untracked files
            await repo.StageAsync(".", new StageOptions { UpdateOnly = true });
            var afterUpdateStage = await repo.RetrieveStatusAsync();
            Assert.Contains(afterUpdateStage.Staged, e => e.FilePath == "tracked.txt");
            Assert.Contains(afterUpdateStage.Untracked, e => e.FilePath == "untracked.txt");

            // StageOptions: IncludeIgnored (--force)
            await repo.StageAsync("debug.log", new StageOptions { IncludeIgnored = true });
            Assert.Contains((await repo.RetrieveStatusAsync()).Added, e => e.FilePath == "debug.log");

            // RemoveAsync with removeFromWorkingDirectory: false (--cached) keeps file on disk
            await repo.Index.RemoveAsync(new[] { "debug.log" }, removeFromWorkingDirectory: false, force: true);
            Assert.True(File.Exists(Path.Combine(temp.Path, "debug.log")));
        }

        [Theory]
        [InlineData("invalid-ref-value")]
        [InlineData("1111111111111111111111111111111111111111")]
        public async Task BrokenHead_DoesNotUnstageTrackedFiles(string brokenRef)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var path = Path.Combine(temp.Path, "tracked");
            File.WriteAllText(path, "original");
            await repo.StageAsync("tracked");
            await repo.CommitAsync("initial");
            File.WriteAllText(path, "staged");
            await repo.StageAsync("tracked");
            var listIndex = new[] { "ls-files", "--stage" };
            var before = (await repo.ExecuteRawAsync(listIndex)).StandardOutput;
            Assert.NotEmpty(before);

            File.WriteAllText(Path.Combine(temp.Path, ".git", "refs", "heads", "main"), brokenRef + "\n");
            await Assert.ThrowsAnyAsync<GitException>(() => repo.UnstageAsync("tracked"));
            Assert.Equal(before, (await repo.ExecuteRawAsync(listIndex)).StandardOutput);
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Commits.ResolveIdAsync("HEAD"));
        }

        [Fact]
        public async Task InvalidLiteralPath_CannotReadOrStageAnotherFile()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "sample.txt");
            File.WriteAllText(file, "base");
            await repo.StageAllAsync();
            await repo.CommitAsync("base");
            File.WriteAllText(file, "changed");

            const string invalid = "sample.txt\0other";
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ReadFileTextAsync("HEAD", invalid));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.StageAsync(invalid));
            Assert.Empty((await repo.RetrieveStatusAsync()).AllStaged);
        }
    }
}
