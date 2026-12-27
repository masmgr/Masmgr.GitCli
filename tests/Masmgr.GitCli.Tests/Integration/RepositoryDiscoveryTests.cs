using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class RepositoryDiscoveryTests
    {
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
        public async Task NestedPaths_AllowDiscoveryButRequireTheRootForExactOpen()
        {
            using var temp = new TempDirectory();
            var root = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var nested = Directory.CreateDirectory(Path.Combine(temp.Path, "src")).FullName;
            var file = Path.Combine(nested, "日本語 file.txt");
            File.WriteAllText(file, "first");

            Assert.False(GitRepository.IsValid(nested));
            Assert.False(await GitRepository.IsValidAsync(file));
            Assert.True(GitRepository.IsInsideRepository(nested));
            Assert.True(await GitRepository.IsInsideRepositoryAsync(file));
            var gitDir = GitRepository.Discover(file)!;
            Assert.True(GitRepository.IsValid(gitDir));
            var discovered = new GitRepository(gitDir);
            Assert.Throws<RepositoryNotFoundException>(() => new GitRepository(nested));
            var repo = GitRepository.OpenFrom(nested);
            Assert.Equal(root.WorkingDirectory, repo.WorkingDirectory);
            Assert.Equal(root.WorkingDirectory, discovered.WorkingDirectory);
            Assert.Equal(root.WorkingDirectory, new GitRepository(temp.Path).WorkingDirectory);
            Assert.Equal(root.WorkingDirectory, (await GitRepository.OpenFromAsync(file)).WorkingDirectory);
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
