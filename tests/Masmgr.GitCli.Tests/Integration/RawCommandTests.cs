using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class RawCommandTests
    {
        [Fact]
        [Trait("Category", "Concurrency")]
        public async Task RawRemoteWrite_WaitsForActiveReaders()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var nested = Path.Combine(temp.Path, "sub");
            Directory.CreateDirectory(Path.Combine(nested, ".git"));
            var writer = await GitRepository.OpenFromAsync(nested);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var args = new[] { "remote", "-v", "add", "other", "../other" };
            await using (var log = repo.Commits.StreamAsync(cancellationToken: deadline.Token).GetAsyncEnumerator())
            {
                Assert.True(await log.MoveNextAsync());
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    writer.ExecuteRawAsync(args, cancellationToken: stop.Token));
            }
            Assert.Empty(await repo.Remotes.ListAsync(deadline.Token));
            await writer.ExecuteRawAsync(args, cancellationToken: deadline.Token);
            Assert.Single(await repo.Remotes.ListAsync(deadline.Token));
        }

        [Theory]
        [InlineData("remote")]
        [InlineData("worktree")]
        [InlineData("stash")]
        public async Task RawSingleArgument_ReachesGit(string command)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var result = await repo.ExecuteRawAsync(new[] { command }, false);
            Assert.True(result.IsSuccess || command == "worktree");
        }

        [Fact]
        public async Task RawRevParse_ReturnsAbbreviatedHead()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });

            var raw = await repo.ExecuteRawAsync(new[] { "rev-parse", "--short", "HEAD" });
            Assert.True(raw.IsSuccess);
            Assert.False(string.IsNullOrWhiteSpace(raw.StandardOutput));
        }
    }
}
