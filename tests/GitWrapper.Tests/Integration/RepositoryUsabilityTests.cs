using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class RepositoryUsabilityTests
    {
        [Fact]
        public async Task NestedPaths_RoundTripFromStatusToIndexAndObjects()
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
            var repo = new GitRepository(nested);
            Assert.Equal(root.WorkingDirectory, repo.WorkingDirectory);
            Assert.Equal(root.WorkingDirectory, discovered.WorkingDirectory);
            Assert.Equal(root.WorkingDirectory, GitRepository.OpenFrom(nested).WorkingDirectory);
            Assert.Equal(root.WorkingDirectory, (await GitRepository.OpenFromAsync(file)).WorkingDirectory);

            var path = Assert.Single(discovered.RetrieveStatus().Untracked).FilePath;
            Assert.Equal("src/日本語 file.txt", path);
            await repo.StageAsync(path);
            var sig = TempDirectory.DefaultSignature;
            var initial = await repo.CommitAsync("initial", sig, sig);
            File.WriteAllText(file, "second");
            repo.Stage(Assert.Single(repo.RetrieveStatus().Modified).FilePath);
            repo.Unstage(Assert.Single(repo.RetrieveStatus().Staged).FilePath);
            Assert.Single(discovered.RetrieveStatus().Modified);
            repo.Stage(path);
            var next = await repo.CommitAsync("next", sig, sig);
            var changed = Assert.Single(repo.Diff.CompareFileNames(initial.Sha, next.Sha));
            Assert.Equal(path, changed);
            Assert.Equal("second", repo.Objects.ReadFileText(next.Sha, changed));
        }

        [Fact]
        public async Task Discovery_PreservesBareAndLinkedRoots()
        {
            using var bare = new TempDirectory();
            await GitRepository.InitAsync(bare.Path, new InitOptions { IsBare = true });
            Assert.True(GitRepository.IsValid(bare.Path));
            Assert.True(GitRepository.OpenFrom(bare.Path).GetInfo().IsBare);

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
            Assert.Single(opened.RetrieveStatus().Untracked);
            Assert.False(repo.RetrieveStatus().IsDirty);
        }

        [Fact]
        public async Task MissingRepository_ThrowsWhileMissingCommitReturnsNull()
        {
            using var temp = new TempDirectory();
            Assert.False(GitRepository.IsInsideRepository(temp.Path));
            Assert.Throws<RepositoryNotFoundException>(() => GitRepository.OpenFrom(temp.Path));
            var repo = new GitRepository(temp.Path);
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => repo.Commits.LookupAsync("HEAD"));
            await Assert.ThrowsAsync<RepositoryNotFoundException>(() => repo.Commits.ResolveIdAsync("HEAD"));
            await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            Assert.Null(repo.Commits.Lookup("HEAD"));
            Assert.Null(repo.Commits.ResolveId("HEAD"));
            Assert.Null(repo.Commits.Lookup(new string('1', 40)));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(false, false)]
        public async Task Status_FiltersUntrackedAndIgnoredIndependently(bool untracked, bool ignored)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, ".gitignore"), "ignored.txt\n");
            repo.Stage(".gitignore");
            File.WriteAllText(Path.Combine(temp.Path, "ignored.txt"), "ignored");
            File.WriteAllText(Path.Combine(temp.Path, "new.txt"), "new");
            var status = await repo.RetrieveStatusAsync(new StatusOptions
            {
                IncludeUntracked = untracked,
                IncludeIgnored = ignored
            });
            Assert.Equal("main", status.BranchName);
            Assert.Single(status.Staged);
            Assert.Equal(untracked, status.Untracked.Any());
            Assert.Equal(ignored, status.Ignored.Any());
        }

        [Fact]
        public async Task UnstagedDeletion_ThrowsEmptyCommitException()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "tracked.txt");
            File.WriteAllText(file, "tracked");
            repo.StageAll();
            repo.Commit("initial");
            File.Delete(file);
            await Assert.ThrowsAsync<EmptyCommitException>(() => repo.CommitAsync("unstaged deletion"));
        }

        [Fact]
        public async Task SquashAndNoCommit_ReportPendingChanges()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            var file = Path.Combine(temp.Path, "test");
            File.WriteAllText(file, "base");
            repo.StageAll();
            var initial = repo.Commit("base", sig, sig);
            repo.Checkout("feature", new CheckoutOptions { CreateBranch = true });
            File.WriteAllText(file, "feature");
            repo.StageAll();
            repo.Commit("feature", sig, sig);
            repo.Checkout("main");
            var squash = await repo.MergeAsync("feature", sig, new MergeOptions { Squash = true });
            Assert.Equal(MergeStatus.PendingCommit, squash.Status);
            Assert.True(squash.RequiresCommit);
            Assert.Equal(initial.Id, squash.PreviousHeadId);
            Assert.Equal(initial.Id, squash.ResultingHeadId);
            Assert.Single(repo.RetrieveStatus().Staged);
            repo.Reset(ResetMode.Hard);
            Assert.True(repo.CherryPick("feature", sig, new CherryPickOptions { NoCommit = true }).RequiresCommit);
            repo.Commit("picked", sig, sig);
            var repeated = await repo.MergeAsync("feature", sig, new MergeOptions { Squash = true });
            Assert.Equal(MergeStatus.UpToDate, repeated.Status);
            Assert.False(repeated.RequiresCommit);
            Assert.True(repo.Revert("HEAD", sig, new RevertOptions { NoCommit = true }).RequiresCommit);
        }
    }
}
