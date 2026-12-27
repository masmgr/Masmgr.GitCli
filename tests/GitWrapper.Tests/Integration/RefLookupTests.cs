using System.IO;
using System.Threading.Tasks;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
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
        public async Task RefLookup_DistinguishesTagsBranchesAndNamePrefixes()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var unborn = await repo.GetHeadAsync();
            Assert.NotNull(unborn);
            Assert.Null(unborn.TipId);
            Assert.Equal("main", unborn.FriendlyName);
            Assert.Equal("refs/heads/main", unborn.CanonicalName);
            Assert.True(unborn.IsCurrentRepositoryHead);
            File.WriteAllText(Path.Combine(temp.Path, "file"), "content");
            await repo.StageAllAsync();
            await repo.CommitAsync("initial", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            Assert.Equal("main", (await repo.Tags.AddAsync("main")).FriendlyName);
            Assert.Equal("main", (await repo.GetHeadAsync())!.FriendlyName);
            await repo.Tags.AddAsync("release/v1");
            Assert.Null(await repo.Tags.GetAsync("release"));
            Assert.Equal("release/v1", (await repo.Branches.AddAsync("release/v1")).FriendlyName);
            Assert.Null(await repo.Branches.GetAsync("release"));
            Assert.Equal("refs/tags/main", (await repo.Tags.GetAsync("refs/tags/main"))!.CanonicalName);
        }

        [Fact]
        public async Task Tags_TargetSpecificCommitsAndPreserveAnnotations()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var filePath = Path.Combine(temp.Path, "code.cs");
            File.WriteAllText(filePath, "line1\nline2\n");
            await repo.StageAllAsync();
            var c1 = await repo.CommitAsync("C1", sig, sig);

            File.WriteAllText(filePath, "line1\nline2-edited\nline3\n");

            await repo.StageAllAsync();
            var c2 = await repo.CommitAsync("C2", sig, sig);

            // Tags (lightweight & annotated)
            var t1 = await repo.Tags.AddAsync("v0.1.0", new TagOptions { Target = c1.Sha });
            Assert.False(t1.IsAnnotated);
            Assert.Equal(c1.Id, t1.TargetId);

            var t2 = await repo.Tags.AddAnnotatedAsync("v0.2.0", "Release 0.2.0", sig);
            Assert.True(t2.IsAnnotated);
            Assert.Equal(c2.Id, t2.TargetId);
            Assert.Contains("Release 0.2.0", t2.AnnotationMessage);

            var v2Tag = await repo.Tags.GetAsync("v0.2.0");
            Assert.NotNull(v2Tag);
            Assert.True(v2Tag!.IsAnnotated);
            Assert.Equal(c2.Id, v2Tag.TargetId);
            Assert.Null(await repo.Tags.GetAsync("nonexistent-tag"));

            Assert.Equal(c1.Id, await repo.Commits.ResolveIdAsync("v0.1.0"));
            Assert.Equal(c2.Id, await repo.Commits.ResolveIdAsync("v0.2.0"));
            Assert.Null(await repo.Commits.ResolveIdAsync("no-such-rev"));

            await repo.Tags.RemoveAsync("v0.1.0");
            Assert.Single(await repo.Tags.ListAsync());
        }
    }
}
