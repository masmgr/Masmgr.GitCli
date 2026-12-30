using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class NetworkIntegrationTests
    {
        [Fact]
        public async Task Network_ClonePushFetchPullAndNonFastForward()
        {
            using var temp = new TempDirectory();
            var barePath = Path.Combine(temp.Path, "remote.git");
            var cloneAPath = Path.Combine(temp.Path, "cloneA");
            var cloneBPath = Path.Combine(temp.Path, "cloneB");

            await GitRepository.InitAsync(barePath, new InitOptions { IsBare = true, InitialBranchName = "main" });

            var repoA = await GitRepository.CloneAsync(barePath, cloneAPath);
            await repoA.Config.SetAsync("user.name", "User A");
            await repoA.Config.SetAsync("user.email", "a@example.com");
            await repoA.Config.SetAsync("commit.gpgsign", "false");

            File.WriteAllText(Path.Combine(cloneAPath, "readme.md"), "hello\n");
            await repoA.StageAllAsync();
            await repoA.CommitAsync("Initial", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            await repoA.Network.PushAsync("origin", "HEAD:main", new PushOptions { SetUpstream = true });

            var remoteRefs = await repoA.Network.ListReferencesAsync("origin");
            Assert.True(remoteRefs.ContainsKey("refs/heads/main"));

            var repoB = await GitRepository.CloneAsync(barePath, cloneBPath);
            await repoB.Config.SetAsync("user.name", "User B");
            await repoB.Config.SetAsync("user.email", "b@example.com");
            await repoB.Config.SetAsync("commit.gpgsign", "false");

            // Push from A, then pull in B
            File.WriteAllText(Path.Combine(cloneAPath, "a.txt"), "from A\n");
            await repoA.StageAllAsync();
            await repoA.CommitAsync("Commit A", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            await repoA.Network.PushAsync("origin", "main");

            await repoB.Network.FetchAsync("origin");
            var pullResult = await repoB.Network.PullAsync("origin", "main");
            Assert.Equal(MergeStatus.FastForward, pullResult.Status);
            Assert.True(File.Exists(Path.Combine(cloneBPath, "a.txt")));

            // Diverge A and B to trigger NonFastForwardException
            File.WriteAllText(Path.Combine(cloneAPath, "a2.txt"), "A2\n");
            await repoA.StageAllAsync();
            await repoA.CommitAsync("A2", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            await repoA.Network.PushAsync("origin", "main");

            File.WriteAllText(Path.Combine(cloneBPath, "b2.txt"), "B2\n");
            await repoB.StageAllAsync();
            await repoB.CommitAsync("B2", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);

            await Assert.ThrowsAsync<NonFastForwardException>(() => repoB.Network.PushAsync("origin", "main"));
        }

        [Theory]
        [InlineData(null, false, MergeStatus.NonFastForward)]
        [InlineData("pull.rebase", false, MergeStatus.NonFastForward)]
        [InlineData("branch.main.rebase", false, MergeStatus.NonFastForward)]
        [InlineData("pull.rebase", true, MergeStatus.Rebased)]
        public async Task Pull_UsesExplicitStrategyOnDivergence(string? key, bool rebase, MergeStatus expected)
        {
            using var source = new TempDirectory();
            using var target = new TempDirectory();
            var origin = await TempDirectory.CreateInitializedRepoAsync(source.Path);
            await origin.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var repo = await GitRepository.CloneAsync(source.Path, target.Path);
            await repo.Config.SetAsync("user.name", "Test User");
            await repo.Config.SetAsync("user.email", "test@example.com");
            await repo.Config.SetAsync("commit.gpgsign", "false");
            if (key != null)
            {
                await repo.Config.SetAsync(key, rebase ? "false" : "true");
            }
            File.WriteAllText(Path.Combine(source.Path, "upstream"), "one");
            await origin.StageAllAsync();
            await origin.CommitAsync("upstream");
            File.WriteAllText(Path.Combine(target.Path, "local"), "two");
            await repo.StageAllAsync();
            await repo.CommitAsync("local");
            Assert.Equal(expected, (await repo.Network.PullAsync(options: new PullOptions { Rebase = rebase })).Status);
        }

        [Fact]
        public async Task Pull_RequiresRemoteAndUsesExplicitBranch()
        {
            using var source = new TempDirectory();
            using var destination = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(source.Path);
            var empty = new CommitOptions { AllowEmptyCommit = true };
            var original = repo.Commit("base", options: empty);
            var clone = await GitRepository.CloneAsync(source.Path, destination.Path);
            repo.Checkout("topic", new CheckoutOptions { CreateBranch = true });
            var topic = repo.Commit("topic", options: empty);
            repo.Checkout("main");
            repo.Commit("main", options: empty);
            await Assert.ThrowsAsync<ArgumentException>(() => clone.Network.PullAsync(branchName: "topic"));
            Assert.Equal(original.Id, clone.GetHeadCommit()!.Id);
            var result = await clone.Network.PullAsync("origin", "topic", TempDirectory.DefaultSignature);
            Assert.Equal(topic.Id, result.ResultingHeadId);
            Assert.Equal(topic.Id, clone.GetHeadCommit()!.Id);
        }

        [Fact]
        public async Task Remote_UpdatesFetchAndPushUrlsIndependently()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

            var added = await repo.Remotes.AddAsync("upstream", "https://example.com/a.git");
            Assert.Equal("upstream", added.Name);
            await repo.Remotes.UpdateUrlAsync("upstream", "https://example.com/b.git");
            await repo.Remotes.UpdateUrlAsync("upstream", "git@example.com:b.git", pushUrlOnly: true);

            var fetchedRemote = await repo.Remotes.GetAsync("upstream");
            Assert.Equal("https://example.com/b.git", fetchedRemote?.Url);
            Assert.Equal("git@example.com:b.git", fetchedRemote?.PushUrl);

            await repo.Remotes.RemoveAsync("upstream");
            Assert.Null(await repo.Remotes.GetAsync("upstream"));
        }
    }
}
