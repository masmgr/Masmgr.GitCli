using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class WorktreeDiscoveryTests
    {
        [Fact]
        public async Task BareDotGit_ReopeningNeverExposesTheParentAsAWorktree()
        {
            using var temp = new TempDirectory();
            var gitDir = Path.Combine(temp.Path, ".git");
            await GitRepository.InitAsync(gitDir, new InitOptions { IsBare = true });
            var marker = Path.Combine(temp.Path, "marker.txt");
            File.WriteAllText(marker, "parent");

            var exact = new GitRepository(gitDir);
            var discovered = await GitRepository.OpenFromAsync(temp.Path);
            foreach (var repo in new[] { exact, discovered })
            {
                Assert.Equal(gitDir, repo.WorkingDirectory, ignoreCase: true);
                Assert.True((await repo.GetInfoAsync()).IsBare);
                Assert.Null((await repo.GetSnapshotAsync()).Status);
                await Assert.ThrowsAnyAsync<GitException>(() => repo.Maintenance.CleanAsync(new CleanOptions { DryRun = true }));
            }
            Assert.Equal("parent", File.ReadAllText(marker));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ConfiguredWorktree_UsesGitRootForBothDiscoveryAndStaging(bool relative)
        {
            using var temp = new TempDirectory();
            using var external = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var actual = relative ? Directory.CreateDirectory(Path.Combine(temp.Path, "actual")).FullName : external.Path;
            await repo.Config.SetAsync("core.worktree", relative ? "../actual" : actual);
            File.WriteAllText(Path.Combine(temp.Path, "item"), "parent");
            File.WriteAllText(Path.Combine(actual, "item"), "worktree");

            var exact = new GitRepository(temp.Path);
            var admin = new GitRepository(Path.Combine(temp.Path, ".git"));
            var discovered = await GitRepository.OpenFromAsync(temp.Path);
            foreach (var opened in new[] { exact, admin, discovered })
            {
                Assert.Equal(actual, opened.WorkingDirectory, ignoreCase: true);
                Assert.Equal(actual, (await opened.GetInfoAsync()).WorkingDirectory, ignoreCase: true);
            }
            await exact.StageAsync("item");
            Assert.Equal("worktree", (await discovered.ExecuteRawAsync(new[] { "show", ":item" })).StandardOutput);
        }

        [Fact]
        public async Task ReinitializingRepository_PreservesConfiguredWorktree()
        {
            using var temp = new TempDirectory();
            using var workTree = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.Config.SetAsync("core.worktree", workTree.Path);

            var reinitialized = await GitRepository.InitAsync(temp.Path);
            Assert.Equal(workTree.Path, reinitialized.WorkingDirectory, ignoreCase: true);
        }

        [Fact]
        public async Task SeparateGitDirectory_NeverServesAsItsOwnWorktree()
        {
            using var temp = new TempDirectory();
            var admin = Path.Combine(temp.Path, "metadata");
            var checkout = Path.Combine(temp.Path, "checkout");
            await new CliWrapGitCommandExecutor().ExecuteAsync(new GitCommandRequest(
                new[] { "init", "--separate-git-dir", admin, checkout }, temp.Path));

            var opened = await GitRepository.OpenFromAsync(checkout);
            Assert.Equal(checkout, opened.WorkingDirectory, ignoreCase: true);
            Assert.Equal(admin, (await opened.GetInfoAsync()).Path, ignoreCase: true);
            Assert.Throws<InvalidDataException>(() => new GitRepository(admin));
        }

        [Fact]
        public async Task MainGitDirectory_OpensTheContainingWorktree()
        {
            using var temp = new TempDirectory();
            await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var gitDir = await GitRepository.DiscoverAsync(temp.Path);
            var repo = new GitRepository(gitDir!);
            Assert.Equal(temp.Path, repo.WorkingDirectory, ignoreCase: true);
            Assert.False((await repo.GetInfoAsync()).IsBare);
        }

        [Theory]
        [InlineData(".GIT")]
        [InlineData(".Git")]
        public async Task GitDirectoryCasing_FollowsThePlatformForOpeningAndLocking(string name)
        {
            using var temp = new TempDirectory();
            await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var admin = Path.Combine(temp.Path, name);
            var key = RepositoryPaths.LockIdentity(temp.Path, admin);
            var expected = RepositoryPaths.LockIdentity(temp.Path, Path.Combine(temp.Path, ".git"));
            if (Path.DirectorySeparatorChar != '\\')
            {
                Assert.NotEqual(expected, key);
                return;
            }

            Assert.Equal(expected, key);
            Assert.True(await GitRepository.IsValidAsync(admin));
            var exact = new GitRepository(admin);
            var opened = await GitRepository.OpenFromAsync(admin);
            Assert.Equal(temp.Path, exact.WorkingDirectory, ignoreCase: true);
            Assert.Equal(temp.Path, opened.WorkingDirectory, ignoreCase: true);
            Assert.False((await exact.GetInfoAsync()).IsBare);
        }

        [Fact]
        public async Task Discovery_PreservesBareRootWithoutWorktreeStatus()
        {
            using var bare = new TempDirectory();
            await GitRepository.InitAsync(bare.Path, new InitOptions { IsBare = true });
            Assert.True(GitRepository.IsValid(bare.Path));
            var opened = GitRepository.OpenFrom(bare.Path);
            Assert.Equal(bare.Path, opened.WorkingDirectory, ignoreCase: true);
            Assert.True(opened.GetInfo().IsBare);
            Assert.Null(opened.GetSnapshot().Status);
        }

        [Fact]
        public async Task Discovery_PreservesDetachedLinkedWorktreeRoot()
        {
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
    }
}
