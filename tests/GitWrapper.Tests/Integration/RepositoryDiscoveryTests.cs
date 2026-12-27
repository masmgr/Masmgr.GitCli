using System;
using System.IO;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class RepositoryDiscoveryTests
    {
        [Fact]
        public async Task MissingNestedRepository_CannotReadOrStageInItsParent()
        {
            using var temp = new TempDirectory();
            var parent = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var path = Path.Combine(temp.Path, "child");
            var created = await TempDirectory.CreateInitializedRepoAsync(path, "inner");
            var exact = new GitRepository(path);
            var discovered = await GitRepository.OpenFromAsync(path);
            File.WriteAllText(Path.Combine(path, "file"), "child");
            Directory.Move(Path.Combine(path, ".git"), Path.Combine(path, "saved.git"));

            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => created.GetHeadAsync());
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => exact.StageAsync("file"));
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => discovered.ExecuteRawAsync(new[] { "add", "--", "file" }));
            Assert.Empty((await parent.RetrieveStatusAsync()).AllStaged);
            Assert.Equal(parent.WorkingDirectory, GitRepository.OpenFrom(path).WorkingDirectory);
        }

        [Fact]
        public async Task MissingBareRepository_DoesNotDiscoverItsParent()
        {
            using var temp = new TempDirectory();
            await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var path = Path.Combine(temp.Path, "child.git");
            var bare = await GitRepository.InitAsync(path, new InitOptions { IsBare = true });
            var opened = new GitRepository(path);
            Assert.True((await bare.GetInfoAsync()).IsBare);
            File.Move(Path.Combine(path, "HEAD"), Path.Combine(path, "saved-head"));

            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => bare.GetHeadAsync());
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => opened.GetInfoAsync());
        }

        [Fact]
        public async Task LinkedWorktree_RejectsMissingOrRedirectedGitFile()
        {
            using var temp = new TempDirectory();
            using var linked = new TempDirectory();
            var main = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await main.CommitAsync("initial", options: new CommitOptions { AllowEmptyCommit = true });
            await main.Worktrees.AddAsync(linked.Path, options: new WorktreeAddOptions { Detach = true });
            var opened = await GitRepository.OpenFromAsync(linked.Path);
            var marker = Path.Combine(linked.Path, ".git");
            var saved = marker + ".saved";
            File.WriteAllText(Path.Combine(linked.Path, "file"), "linked");
            File.Move(marker, saved);
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => opened.StageAsync("file"));

            File.WriteAllText(marker, "gitdir: " + Path.Combine(temp.Path, ".git") + "\n");
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => opened.StageAsync("file"));
            Assert.Empty((await main.RetrieveStatusAsync()).AllStaged);
            File.Copy(saved, marker, overwrite: true);
            Assert.Empty((await opened.RetrieveStatusAsync()).AllStaged);
        }

        [Fact]
        public async Task Lifecycle_InitDiscoverIsValidAndInfo()
        {
            using var temp = new TempDirectory();
            Assert.False(await GitRepository.IsValidAsync(temp.Path));
            Assert.Null(await GitRepository.DiscoverAsync(temp.Path));

            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path, "main");

            Assert.True(await GitRepository.IsValidAsync(temp.Path));
            var subDir = Path.Combine(temp.Path, "nested", "folder");
            Directory.CreateDirectory(subDir);

            var discovered = await GitRepository.DiscoverAsync(subDir);
            Assert.NotNull(discovered);
            Assert.EndsWith(".git", discovered, StringComparison.OrdinalIgnoreCase);

            var info = await repo.GetInfoAsync();
            Assert.False(info.IsBare);
            Assert.True(info.IsHeadUnborn);
            Assert.False(info.IsHeadDetached);
            Assert.Equal(Path.GetFullPath(temp.Path), info.WorkingDirectory, ignoreCase: true);
        }

        [Fact]
        public async Task OpenFrom_IgnoresEmptyNestedGitDirectory()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var nested = Path.Combine(temp.Path, "sub");
            Directory.CreateDirectory(Path.Combine(nested, ".git"));
            var opened = await GitRepository.OpenFromAsync(nested);
            Assert.Equal(repo.WorkingDirectory, opened.WorkingDirectory);
            Assert.False(await GitRepository.IsValidAsync(nested));
            File.WriteAllText(Path.Combine(nested, "file"), "data");
            await opened.StageAsync("sub/file");
            Assert.Equal("sub/file", Assert.Single(repo.RetrieveStatus().AllStaged).FilePath);
        }

        [Fact]
        public async Task Discovery_PreservesBareAndLinkedRoots()
        {
            using var bare = new TempDirectory();
            await GitRepository.InitAsync(bare.Path, new InitOptions { IsBare = true });
            Assert.True(GitRepository.IsValid(bare.Path));
            Assert.True(GitRepository.OpenFrom(bare.Path).GetInfo().IsBare);
            Assert.Null(GitRepository.OpenFrom(bare.Path).GetSnapshot().Status);

            using var main = new TempDirectory();
            using var linked = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(main.Path);
            File.WriteAllText(Path.Combine(main.Path, "test"), "main");
            repo.StageAll();
            repo.Commit("initial", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            await repo.Worktrees.AddAsync(linked.Path, options: new WorktreeAddOptions { Detach = true });
            var nested = Directory.CreateDirectory(Path.Combine(linked.Path, "nested")).FullName;
            Assert.True(await GitRepository.IsValidAsync(linked.Path));
            Assert.False(await GitRepository.IsValidAsync(nested));
            var opened = new GitRepository(GitRepository.Discover(nested)!);
            Assert.Equal(linked.Path, opened.WorkingDirectory, ignoreCase: true);
            Assert.True(opened.GetInfo().IsHeadDetached);
            File.WriteAllText(Path.Combine(nested, "change"), "linked");
            var status = opened.RetrieveStatus();
            Assert.Single(status.Untracked);
            Assert.Null(status.BranchName);
            var snapshot = await opened.GetSnapshotAsync();
            Assert.True(snapshot.Info.IsHeadDetached);
            Assert.False(snapshot.Info.IsHeadUnborn);
            Assert.Null(snapshot.Status!.BranchName);
            Assert.Equal("HEAD", snapshot.Head!.CanonicalName);
            Assert.Equal(status.HeadCommitId, snapshot.Head.TipId);
            Assert.False(repo.RetrieveStatus().IsDirty);
        }

        [Fact]
        public async Task MissingRepository_ThrowsWhileMissingCommitReturnsNull()
        {
            using var temp = new TempDirectory();
            Assert.False(GitRepository.IsInsideRepository(temp.Path));
            Assert.Throws<RepositoryNotFoundException>(() => GitRepository.OpenFrom(temp.Path));
            Assert.Throws<RepositoryNotFoundException>(() => new GitRepository(temp.Path));
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var marker = Path.Combine(temp.Path, ".git");
            var backup = Path.Combine(temp.Path, "saved.git");
            Directory.Move(marker, backup);
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => repo.Commits.LookupAsync("HEAD"));
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => repo.Commits.ResolveIdAsync("HEAD"));
            Directory.Move(backup, marker);
            Assert.Null(repo.Commits.Lookup("HEAD"));
            Assert.Null(repo.Commits.ResolveId("HEAD"));
            Assert.Null(repo.Commits.Lookup(new string('1', 40)));
        }

        [Fact]
        public async Task BrokenConfig_PreservesTheOriginalErrorDuringDiscovery()
        {
            using var temp = new TempDirectory();
            await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, ".git", "config"), "[invalid\n");
            var error = await Assert.ThrowsAsync<GitException>(() => GitRepository.DiscoverAsync(temp.Path));
            Assert.Contains("config", error.StandardError, StringComparison.OrdinalIgnoreCase);
            Assert.Throws<GitException>(() => GitRepository.IsValid(temp.Path));
            Assert.Throws<GitException>(() => GitRepository.IsInsideRepository(temp.Path));
            Assert.Throws<GitException>(() => GitRepository.OpenFrom(temp.Path));
            Assert.Throws<GitException>(() => GitRepository.TryOpenFrom(temp.Path, out _));
            Assert.Throws<GitException>(() => new GitRepository(temp.Path));
        }
    }
}
