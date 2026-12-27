using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LibGit2Sharp;
using Masmgr.GitCli.Tests.Integration;
using Xunit;

namespace Masmgr.GitCli.CompatibilityTests
{
    public class ConsumerWorkflowTests
    {
        [Fact]
        public async Task RemoteInspector_ListsTheSameAdvertisedBranchesAndTagsWithoutFetching()
        {
            using var server = new TempDirectory();
            using var client = new TempDirectory();
            var source = await TempDirectory.CreateInitializedRepoAsync(server.Path);
            source.Commit("base", options: new Options.CommitOptions { AllowEmptyCommit = true });
            source.Branches.Add("feature/demo");
            source.Tags.Add("v1");
            var repo = await TempDirectory.CreateInitializedRepoAsync(client.Path);
            repo.Remotes.Add("team", new Uri(server.Path).AbsoluteUri);
            using var legacy = new Repository(client.Path);
            var remote = legacy.Network.Remotes["team"];
            Assert.Equal(remote.Url, (await repo.Remotes.GetAsync("team"))!.Url);
            var expected = legacy.Network.ListReferences(remote)
                .Where(r => r.CanonicalName.StartsWith("refs/", StringComparison.Ordinal))
                .ToDictionary(r => r.CanonicalName, r => r.TargetIdentifier, StringComparer.Ordinal);
            var actual = await repo.Network.ListReferencesAsync("team");
            Assert.Equal(3, expected.Count);
            Assert.Equal(expected.Count, actual.Keys.Count(k => k.StartsWith("refs/", StringComparison.Ordinal)));
            foreach (var pair in expected)
            {
                Assert.Equal(pair.Value, actual[pair.Key].Sha);
            }

            Assert.Empty(repo.Branches.List());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(60)]
        public async Task SignatureAndBoundedHistory_MatchConfiguredIdentityAndReachableCommits(int intervalSeconds)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            repo.Config.Set("user.name", "開発者");
            var when = TempDirectory.DefaultSignature.When;
            using var legacy = new Repository(temp.Path);
            var expected = legacy.Config.BuildSignature(when);
            var actual = await repo.Config.BuildSignatureAsync(when);
            Assert.NotNull(actual);
            Assert.Equal(expected.Name, actual.Name);
            Assert.Equal(expected.Email, actual.Email);
            Assert.Equal(expected.When.Offset, actual.When.Offset);
            Assert.Equal(expected.When, actual.When);
            var subjects = new[] { "base", "second", "更新" };
            for (var i = 0; i < subjects.Length; i++)
            {
                var signature = repo.Config.BuildSignature(when.AddSeconds(i * intervalSeconds));
                repo.Commit(subjects[i], signature, signature, new Options.CommitOptions { AllowEmptyCommit = true });
            }

            // Equal timestamps can change which commits fall inside a time-sorted limit.
            var count = intervalSeconds == 0 ? subjects.Length : 2;
            var recent = legacy.Commits.Take(count).ToArray();
            var summaries = await repo.Commits.QuerySummariesAsync(new Options.LogOptions { MaxCount = count });
            Assert.Equal(count, recent.Length);
            Assert.Equal(summaries.Select(c => c.Sha), repo.Commits.GetRecent(count).Select(c => c.Sha));
            if (intervalSeconds == 0)
            {
                recent = recent.OrderBy(c => c.Sha, StringComparer.Ordinal).ToArray();
                summaries = summaries.OrderBy(c => c.Sha, StringComparer.Ordinal).ToArray();
            }

            Assert.Equal(recent.Select(c => c.Sha), summaries.Select(c => c.Sha));
            Assert.Equal(recent.Select(c => c.MessageShort), summaries.Select(c => c.Subject));
            Assert.Equal(recent.Select(c => c.Author.Name), summaries.Select(c => c.AuthorName));
        }

        [Fact]
        public async Task BatchReads_MatchPinnedTreeForBinaryEmptyAndMissingFiles()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            const string name = "日本語 data.bin";
            File.WriteAllBytes(Path.Combine(temp.Path, name), new byte[] { 0, 13, 10, 255 });
            File.WriteAllBytes(Path.Combine(temp.Path, "empty"), Array.Empty<byte>());
            repo.StageAll();
            var first = repo.Commit("base");
            File.WriteAllText(Path.Combine(temp.Path, name), "changed");
            repo.StageAll();
            repo.Commit("next");
            using var legacy = new Repository(temp.Path);
            var tree = legacy.Lookup<Commit>(first.Sha).Tree;
            var files = await repo.Objects.ReadFilesBatchAsync(first.Sha, new[] { name, "empty", "missing" });
            Assert.Null(tree["missing"]);
            Assert.Null(files["missing"]);
            foreach (var path in new[] { name, "empty" })
            {
                using var stream = ((Blob)tree[path].Target).GetContentStream();
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                Assert.Equal(buffer.ToArray(), files[path]);
            }
        }
    }
}
