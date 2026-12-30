using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Unstage_OnUnbornBranchIgnoresATagNamedHead(bool usePathSpec)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "sample.txt");
            File.WriteAllText(file, "old content");
            await repo.StageAsync("sample.txt");
            var tagged = await repo.CommitAsync("tagged");
            await repo.ExecuteRawAsync(new[] { "update-ref", "refs/tags/HEAD", tagged.Sha });
            await repo.ExecuteRawAsync(new[] { "symbolic-ref", "HEAD", "refs/heads/empty" });
            await repo.ExecuteRawAsync(new[] { "read-tree", "--empty" });

            File.WriteAllText(file, "new content");
            File.WriteAllText(Path.Combine(temp.Path, "keep.cs"), "keep staged");
            await repo.StageAllAsync();
            if (usePathSpec)
            {
                await repo.UnstageByPathSpecAsync("*.txt");
            }
            else
            {
                await repo.UnstageAsync("sample.txt");
            }

            var index = await repo.ExecuteRawAsync(new[] { "ls-files", "-z" });
            Assert.Equal("keep.cs\0", index.StandardOutput);
            Assert.Equal("new content", File.ReadAllText(file));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Unstage_BeforeFirstCommitPreservesEditsMadeAfterStaging(bool usePathSpec)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "beta.txt");
            File.WriteAllText(file, "staged");
            File.WriteAllText(Path.Combine(temp.Path, "keep.cs"), "keep staged");
            await repo.StageAllAsync();
            File.WriteAllText(file, "edited after staging");

            if (usePathSpec)
            {
                await repo.UnstageByPathSpecAsync("*.txt");
            }
            else
            {
                repo.Unstage("beta.txt");
            }

            var status = await repo.RetrieveStatusAsync();
            Assert.Equal("beta.txt", Assert.Single(status.Untracked).FilePath);
            Assert.Equal("keep.cs", Assert.Single(status.AllStaged).FilePath);
            Assert.Equal("edited after staging", File.ReadAllText(file));
        }

        [Fact]
        public async Task Unstage_PreservesTrackedFileChangesAfterFirstCommit()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithModifiedFileAsync(temp.Path);
            await repo.StageAsync("tracked.txt");
            Assert.Contains((await repo.RetrieveStatusAsync()).Staged, e => e.FilePath == "tracked.txt");

            await repo.UnstageAsync("tracked.txt");
            var after = await repo.RetrieveStatusAsync();
            Assert.Empty(after.Staged);
            Assert.Contains(after.Modified, e => e.FilePath == "tracked.txt");
        }

        [Fact]
        public async Task Status_FiltersIgnoredUntrackedAndModifiedFilesByOptionsAndPath()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithModifiedFileAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, "debug.log"), "ignored\n");
            File.WriteAllText(Path.Combine(temp.Path, "untracked.txt"), "new\n");

            var withIgnored = await repo.RetrieveStatusAsync(new StatusOptions { IncludeIgnored = true });
            Assert.Contains(withIgnored.Ignored, e => e.FilePath == "debug.log");

            var withoutUntracked = await repo.RetrieveStatusAsync(new StatusOptions { IncludeUntracked = false });
            Assert.Empty(withoutUntracked.Untracked);
            Assert.Contains(withoutUntracked.Modified, e => e.FilePath == "tracked.txt");

            var filtered = await repo.RetrieveStatusAsync(new StatusOptions { PathSpec = new[] { "untracked.txt" } });
            Assert.Equal("untracked.txt", Assert.Single(filtered.Entries).FilePath);
        }

        [Fact]
        public async Task Stage_UpdateOnlySkipsUntrackedFiles()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithModifiedFileAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, "untracked.txt"), "new\n");

            await repo.StageAsync(".", new StageOptions { UpdateOnly = true });
            var status = await repo.RetrieveStatusAsync();
            Assert.Contains(status.Staged, e => e.FilePath == "tracked.txt");
            Assert.Contains(status.Untracked, e => e.FilePath == "untracked.txt");
        }

        [Fact]
        public async Task Stage_IncludeIgnoredAddsIgnoredFile()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithIgnoredFileAsync(temp.Path);

            await repo.StageAsync("debug.log", new StageOptions { IncludeIgnored = true });
            Assert.Contains((await repo.RetrieveStatusAsync()).Added, e => e.FilePath == "debug.log");
        }

        [Fact]
        public async Task Remove_CachedKeepsFileOnDiskAndClearsIndexEntry()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithIgnoredFileAsync(temp.Path);
            await repo.StageAsync("debug.log", new StageOptions { IncludeIgnored = true });

            await repo.Index.RemoveAsync(new[] { "debug.log" }, removeFromWorkingDirectory: false, force: true);
            Assert.True(File.Exists(Path.Combine(temp.Path, "debug.log")));
            Assert.Empty((await repo.RetrieveStatusAsync()).AllStaged);
        }

        private static async Task<GitRepository> CreateWithModifiedFileAsync(string path)
        {
            var repo = await TempDirectory.CreateInitializedRepoAsync(path);
            File.WriteAllText(Path.Combine(path, ".gitignore"), "*.log\n");
            File.WriteAllText(Path.Combine(path, "tracked.txt"), "v1\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Initial", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            File.WriteAllText(Path.Combine(path, "tracked.txt"), "v2\n");
            return repo;
        }

        private static async Task<GitRepository> CreateWithIgnoredFileAsync(string path)
        {
            var repo = await TempDirectory.CreateInitializedRepoAsync(path);
            File.WriteAllText(Path.Combine(path, ".gitignore"), "*.log\n");
            await repo.StageAsync(".gitignore");
            await repo.CommitAsync("Ignore logs");
            File.WriteAllText(Path.Combine(path, "debug.log"), "ignored\n");
            return repo;
        }

        [Theory]
        [InlineData("invalid-ref-value")]
        [InlineData("1111111111111111111111111111111111111111")]
        [InlineData("HEAD^{tree}")]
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

            if (brokenRef == "HEAD^{tree}")
            {
                brokenRef = (await repo.ExecuteRawAsync(new[] { "rev-parse", brokenRef })).StandardOutput.Trim();
            }
            File.WriteAllText(Path.Combine(temp.Path, ".git", "refs", "heads", "main"), brokenRef + "\n");
            await Assert.ThrowsAnyAsync<GitException>(() => repo.UnstageAsync("tracked"));
            Assert.Equal(before, (await repo.ExecuteRawAsync(listIndex)).StandardOutput);
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Commits.ResolveIdAsync("HEAD"));
            await Assert.ThrowsAnyAsync<GitException>(() => repo.GetHeadCommitAsync());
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
