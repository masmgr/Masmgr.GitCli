using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class ImplicitHeadTests
    {
        [Theory]
        [InlineData("refs/tags/HEAD")]
        [InlineData("refs/heads/HEAD")]
        public async Task UnbornHead_RejectsImplicitWritesAndHasNoHistory(string alias)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, "file"), "seed");
            await repo.StageAllAsync();
            var seed = await repo.CommitAsync("seed");
            await repo.ExecuteRawAsync(alias == "refs/tags/HEAD"
                ? new[] { "update-ref", alias, seed.Sha }
                : new[] { "symbolic-ref", alias, "refs/heads/main" });
            await repo.ExecuteRawAsync(new[] { "symbolic-ref", "HEAD", "refs/heads/empty" });

            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Branches.AddAsync("topic"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Tags.AddAsync("light"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Tags.AddAnnotatedAsync("release", "message"));
            Assert.Null(await repo.Branches.GetAsync("topic"));
            Assert.Null(await repo.Tags.GetAsync("light"));
            Assert.Null(await repo.Tags.GetAsync("release"));

            Assert.Empty(await repo.Commits.QueryByAsync());
            Assert.Empty(repo.Commits.QuerySummaries());
            Assert.Empty(repo.Commits.GetRecent(5));
            Assert.Empty(await repo.Commits.GetFileHistoryAsync("file"));
            await using var stream = repo.Commits.StreamAsync().GetAsyncEnumerator();
            Assert.False(await stream.MoveNextAsync());

            // An explicit revision still uses Git's name lookup rules.
            var target = new TagOptions { Target = "HEAD" };
            Assert.Equal(seed.Id, (await repo.Branches.AddAsync("topic", "HEAD")).TipId);
            Assert.Equal(seed.Id, (await repo.Tags.AddAsync("light", target)).TargetId);
            Assert.Equal(seed.Id, (await repo.Tags.AddAnnotatedAsync("release", "message", options: target)).TargetId);
            var history = await repo.Commits.QueryByAsync(new LogOptions { IncludeReachableFrom = "HEAD" });
            Assert.Equal(seed.Id, Assert.Single(history).Id);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ImplicitWrites_UseTheExactTipAndPreserveBranchTracking(bool detached)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var empty = new CommitOptions { AllowEmptyCommit = true };
            var other = await repo.CommitAsync("other", options: empty);
            var current = await repo.CommitAsync("current", options: empty);
            if (detached)
            {
                await repo.CheckoutAsync(current.Sha);
            }
            await repo.ExecuteRawAsync(new[] { "update-ref", "refs/tags/HEAD", other.Sha });
            await repo.Config.SetAsync("branch.autoSetupMerge", "always");

            Assert.Equal(current.Id, (await repo.Branches.AddAsync("topic")).TipId);
            Assert.Equal(detached ? null : "refs/heads/main", await repo.Config.GetAsync("branch.topic.merge"));
            Assert.Equal(current.Id, (await repo.Tags.AddAsync("light")).TargetId);
            Assert.Equal(current.Id, (await repo.Tags.AddAnnotatedAsync("release", "message")).TargetId);
            Assert.Equal(current.Id, Assert.Single(await repo.Commits.GetRecentAsync(1)).Id);
        }

        [Fact]
        public async Task AnnotatedHead_ResolvesTheCommitWithoutChangingTheRefTip()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var current = await repo.CommitAsync("current", options: new CommitOptions { AllowEmptyCommit = true });
            var tag = await repo.Tags.AddAnnotatedAsync("release", "message");
            await repo.ExecuteRawAsync(new[] { "symbolic-ref", "HEAD", tag.CanonicalName });

            Assert.Equal(tag.TagObjectId, (await repo.GetHeadAsync())!.TipId);
            Assert.Equal(tag.TagObjectId, (await repo.GetSnapshotAsync()).Head!.TipId);
            Assert.Equal(current.Id, (await repo.GetHeadCommitAsync())!.Id);
            Assert.Equal(current.Id, (await repo.Commits.LookupAsync("release"))!.Id);
            Assert.Equal(current.Id, Assert.Single(await repo.Commits.QueryByAsync()).Id);
        }
    }
}
