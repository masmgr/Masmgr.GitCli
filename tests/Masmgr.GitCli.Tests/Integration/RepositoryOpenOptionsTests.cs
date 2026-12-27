using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class RepositoryOpenOptionsTests
    {
        [Fact]
        public async Task ExactOpen_ChecksTheDirectoryAndMarkerBeforeResolvingGit()
        {
            using var temp = new TempDirectory();
            var missing = Path.Combine(temp.Path, "absent");
            var options = new GitRepositoryOptions { GitExecutablePath = missing };

            Assert.Throws<DirectoryNotFoundException>(() => new GitRepository(missing, options));
            Assert.False(await GitRepository.IsValidAsync(missing, options));
            Assert.Throws<RepositoryNotFoundException>(() => new GitRepository(temp.Path, options));
            Assert.False(await GitRepository.IsValidAsync(temp.Path, options));
            await Assert.ThrowsAsync<GitNotFoundException>(() => GitRepository.TryOpenFromAsync(temp.Path, options));

            await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            Assert.Throws<GitNotFoundException>(() => new GitRepository(temp.Path, options));
            await Assert.ThrowsAsync<GitNotFoundException>(() => GitRepository.IsValidAsync(temp.Path, options));
        }

        [Fact]
        public async Task ExactOpen_ChecksTheMarkerBeforeValidatingReadLimits()
        {
            using var temp = new TempDirectory();
            var options = new GitRepositoryOptions { MaxBatchSizeBytes = -1 };

            Assert.Throws<RepositoryNotFoundException>(() => new GitRepository(temp.Path, options));
            Assert.False(await GitRepository.IsValidAsync(temp.Path, options));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>("maxBatchSizeBytes", () =>
                GitRepository.OpenFromAsync(temp.Path, options));

            Directory.CreateDirectory(Path.Combine(temp.Path, ".git"));
            Assert.Throws<ArgumentOutOfRangeException>("maxBatchSizeBytes", () => new GitRepository(temp.Path, options));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>("maxBatchSizeBytes", () =>
                GitRepository.IsValidAsync(temp.Path, options));
        }

        [Fact]
        public async Task Reinitialize_KeepsTheOriginalExecutorWhenReopeningTheWorktree()
        {
            using var temp = new TempDirectory();
            await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var options = new GitRepositoryOptions();
            var commands = 0;
            options.CommandTracer = _ =>
            {
                commands++;
                options.GitExecutablePath = Path.Combine(temp.Path, "missing-git");
                options.CommandTracer = null;
            };

            var repo = await GitRepository.InitAsync(temp.Path, repositoryOptions: options);

            Assert.Equal("Test User", await repo.Config.GetAsync("user.name"));
            Assert.Equal(3, commands); // init, location discovery, config
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OpenFrom_KeepsReadLimitsWhenOptionsChangeDuringDiscovery(bool batch)
        {
            using var temp = new TempDirectory();
            var source = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllBytes(Path.Combine(temp.Path, "file"), new byte[] { 1, 2 });
            await source.StageAsync("file");
            await source.CommitAsync("base");

            var options = new GitRepositoryOptions { MaxBlobSizeBytes = batch ? 2 : 1, MaxBatchSizeBytes = 1 };
            options.CommandTracer = _ =>
            {
                options.MaxBlobSizeBytes = null;
                options.MaxBatchSizeBytes = null;
                options.MaxConcurrentReads = 0;
            };
            var repo = await GitRepository.OpenFromAsync(temp.Path, options);
            Assert.Null(options.MaxBlobSizeBytes);
            Assert.Null(options.MaxBatchSizeBytes);

            if (batch)
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "file" }));
            }
            else
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadFileBytesAsync("HEAD", "file"));
            }
        }
    }
}
