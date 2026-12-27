using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class RefLookupTests
    {
        [Theory]
        [InlineData("origin/release/HEAD")]
        [InlineData("another/HEAD")]
        public async Task RemoteBranches_KeepDirectHeadNamesAndSkipSymbolicHead(string name)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var commit = await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var branch = "refs/remotes/" + name;
            await repo.ExecuteRawAsync(new[] { "update-ref", branch, commit.Sha });
            await repo.ExecuteRawAsync(new[] { "symbolic-ref", "refs/remotes/origin/HEAD", branch });

            var remote = Assert.Single(await repo.Branches.ListAsync(), b => b.IsRemote);
            Assert.Equal(branch, remote.CanonicalName);
            Assert.Equal(commit.Id, (await repo.Branches.GetAsync(name))!.TipId);
            Assert.Null(await repo.Branches.GetAsync("origin/HEAD"));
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

        [Fact]
        public async Task GetHead_ReportsTheUnbornBranch()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var unborn = await repo.GetHeadAsync();
            Assert.NotNull(unborn);
            Assert.Null(unborn.TipId);
            Assert.Equal("main", unborn.FriendlyName);
            Assert.Equal("refs/heads/main", unborn.CanonicalName);
            Assert.True(unborn.IsCurrentRepositoryHead);
        }

        [Fact]
        public async Task RefLookup_DistinguishesATagFromTheCurrentBranchWithTheSameName()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await CommitAsync(repo, "initial");

            Assert.Equal("main", (await repo.Tags.AddAsync("main")).FriendlyName);
            Assert.Equal("main", (await repo.GetHeadAsync())!.FriendlyName);
            Assert.Equal("refs/tags/main", (await repo.Tags.GetAsync("refs/tags/main"))!.CanonicalName);
        }

        [Fact]
        public async Task RefLookup_DoesNotMatchPrefixesOfBranchOrTagNames()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await CommitAsync(repo, "initial");

            await repo.Tags.AddAsync("release/v1");
            Assert.Null(await repo.Tags.GetAsync("release"));
            Assert.Equal("release/v1", (await repo.Branches.AddAsync("release/v1")).FriendlyName);
            Assert.Null(await repo.Branches.GetAsync("release"));
        }

        [Fact]
        public async Task LightweightTag_TargetsTheSpecifiedCommitInsteadOfHead()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var first = await CommitAsync(repo, "first");
            await CommitAsync(repo, "second");

            var tag = await repo.Tags.AddAsync("v1", new TagOptions { Target = first.Sha });

            Assert.False(tag.IsAnnotated);
            Assert.Equal(first.Id, tag.TargetId);
        }

        [Fact]
        public async Task AnnotatedTag_PreservesTheMessageAndHeadCommitOnLookup()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var head = await CommitAsync(repo, "release");

            var created = await repo.Tags.AddAnnotatedAsync("v2", "Release 2.0", TempDirectory.DefaultSignature);
            Assert.True(created.IsAnnotated);
            Assert.Equal(head.Id, created.TargetId);
            Assert.Equal("Release 2.0", created.AnnotationMessage);

            var tag = await repo.Tags.GetAsync("v2");
            Assert.NotNull(tag);
            Assert.True(tag.IsAnnotated);
            Assert.Equal(head.Id, tag.TargetId);
            Assert.Equal(created.AnnotationMessage, tag.AnnotationMessage);
        }

        [Fact]
        public async Task ResolveId_ResolvesBothTagKindsToTheirRespectiveCommits()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var first = await CommitAsync(repo, "first");
            await repo.Tags.AddAsync("v1");
            var second = await CommitAsync(repo, "second");
            await repo.Tags.AddAnnotatedAsync("v2", "Release 2.0");

            Assert.Equal(first.Id, await repo.Commits.ResolveIdAsync("v1"));
            Assert.Equal(second.Id, await repo.Commits.ResolveIdAsync("v2"));
            Assert.Null(await repo.Commits.ResolveIdAsync("no-such-rev"));
        }

        [Fact]
        public async Task RemoveTag_LeavesOtherTagsIntact()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await CommitAsync(repo, "release");
            await repo.Tags.AddAsync("v1");
            await repo.Tags.AddAnnotatedAsync("v2", "Release 2.0");

            await repo.Tags.RemoveAsync("v1");

            Assert.Null(await repo.Tags.GetAsync("v1"));
            Assert.Equal("v2", Assert.Single(await repo.Tags.ListAsync()).FriendlyName);
        }

        private static Task<Models.Commit> CommitAsync(GitRepository repo, string message) =>
            repo.CommitAsync(message, options: new CommitOptions { AllowEmptyCommit = true });
    }
}
