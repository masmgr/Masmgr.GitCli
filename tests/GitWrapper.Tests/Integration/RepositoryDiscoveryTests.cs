using System;
using System.IO;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class RepositoryDiscoveryTests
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
        public async Task MissingNestedRepository_CannotReadOrStageInItsParent()
        {
            using var temp = new TempDirectory();
            var parent = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var path = Path.Combine(temp.Path, "child");
            var created = await TempDirectory.CreateInitializedRepoAsync(path, "inner");
            var exact = new GitRepository(path);
            var discovered = await GitRepository.OpenFromAsync(path);
            File.WriteAllText(Path.Combine(path, "file"), "child");
            Directory.Move(Path.Combine(path, ".git"), Path.Combine(path, "saved.git"));

            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => created.GetHeadAsync());
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => exact.StageAsync("file"));
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => discovered.ExecuteRawAsync(new[] { "add", "--", "file" }));
            Assert.Empty((await parent.RetrieveStatusAsync()).AllStaged);
            Assert.Equal(parent.WorkingDirectory, GitRepository.OpenFrom(path).WorkingDirectory);
        }

        [Fact]
        public async Task MissingBareRepository_DoesNotDiscoverItsParent()
        {
            using var temp = new TempDirectory();
            await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var path = Path.Combine(temp.Path, "child.git");
            var bare = await GitRepository.InitAsync(path, new InitOptions { IsBare = true });
            var opened = new GitRepository(path);
            Assert.True((await bare.GetInfoAsync()).IsBare);
            File.Move(Path.Combine(path, "HEAD"), Path.Combine(path, "saved-head"));

            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => bare.GetHeadAsync());
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => opened.GetInfoAsync());
        }

        [Fact]
        public async Task LinkedWorktree_RejectsMissingOrRedirectedGitFile()
        {
            using var temp = new TempDirectory();
            using var linked = new TempDirectory();
            var main = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await main.CommitAsync("initial", options: new CommitOptions { AllowEmptyCommit = true });
            await main.Worktrees.AddAsync(linked.Path, options: new WorktreeAddOptions { Detach = true });
            var opened = await GitRepository.OpenFromAsync(linked.Path);
            var marker = Path.Combine(linked.Path, ".git");
            var saved = marker + ".saved";
            File.WriteAllText(Path.Combine(linked.Path, "file"), "linked");
            File.Move(marker, saved);
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => opened.StageAsync("file"));

            File.WriteAllText(marker, "gitdir: " + Path.Combine(temp.Path, ".git") + "\n");
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => opened.StageAsync("file"));
            Assert.Empty((await main.RetrieveStatusAsync()).AllStaged);
            File.Copy(saved, marker, overwrite: true);
            Assert.Empty((await opened.RetrieveStatusAsync()).AllStaged);
        }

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

        [Fact]
        public async Task MissingRepository_ThrowsWhileMissingCommitReturnsNull()
        {
            using var temp = new TempDirectory();
            Assert.False(GitRepository.IsInsideRepository(temp.Path));
            Assert.Throws<RepositoryNotFoundException>(() => GitRepository.OpenFrom(temp.Path));
            Assert.Throws<RepositoryNotFoundException>(() => new GitRepository(temp.Path));
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var marker = Path.Combine(temp.Path, ".git");
            var backup = Path.Combine(temp.Path, "saved.git");
            Directory.Move(marker, backup);
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => repo.Commits.LookupAsync("HEAD"));
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => repo.Commits.ResolveIdAsync("HEAD"));
            Directory.Move(backup, marker);
            Assert.Null(repo.Commits.Lookup("HEAD"));
            Assert.Null(repo.Commits.ResolveId("HEAD"));
            Assert.Null(repo.Commits.Lookup(new string('1', 40)));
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
