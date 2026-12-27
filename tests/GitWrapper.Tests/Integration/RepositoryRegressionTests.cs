using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class RepositoryRegressionTests
    {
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

        [Theory]
        [InlineData("pull.rebase", "true", MergeStatus.Rebased)]
        [InlineData("branch.main.rebase", "true", MergeStatus.Rebased)]
        [InlineData("pull.rebase", "false", MergeStatus.NonFastForward)]
        public async Task Pull_ReportsConfiguredIntegration(string key, string value, MergeStatus expected)
        {
            using var source = new TempDirectory();
            using var target = new TempDirectory();
            var origin = await TempDirectory.CreateInitializedRepoAsync(source.Path);
            await origin.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var repo = await GitRepository.CloneAsync(source.Path, target.Path);
            await repo.Config.SetAsync("user.name", "Test User");
            await repo.Config.SetAsync("user.email", "test@example.com");
            await repo.Config.SetAsync("commit.gpgsign", "false");
            await repo.Config.SetAsync(key, value);
            File.WriteAllText(Path.Combine(source.Path, "upstream"), "one");
            await origin.StageAllAsync();
            await origin.CommitAsync("upstream");
            File.WriteAllText(Path.Combine(target.Path, "local"), "two");
            await repo.StageAllAsync();
            await repo.CommitAsync("local");
            Assert.Equal(expected, (await repo.Network.PullAsync()).Status);
        }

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
        public async Task Tags_PreserveControlCharactersAcrossMultipleRecords()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            const string message = "part1\u001fpart2\npart3\u001epart4";
            var tag = await repo.Tags.AddAnnotatedAsync("a", message);
            Assert.Equal(message, tag.AnnotationMessage);
            await repo.Tags.AddAsync("b");
            var tags = await repo.Tags.ListAsync();
            Assert.Equal(2, tags.Count);
            Assert.Equal(message, Assert.Single(tags, t => t.IsAnnotated).AnnotationMessage);
            Assert.Equal("b", Assert.Single(tags, t => !t.IsAnnotated).FriendlyName);
        }
    }
}
