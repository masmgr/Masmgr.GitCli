using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class WorkingTreeStatusTests
    {
        [Fact]
        public async Task WorkingTree_StageUnstageCommitLogAndJapanesePaths()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

            var jpFile = "ドキュメント/日本語ファイル.txt";
            var fullJpPath = Path.Combine(temp.Path, jpFile);
            Directory.CreateDirectory(Path.GetDirectoryName(fullJpPath)!);
            File.WriteAllText(fullJpPath, "こんにちは世界\nLine 2\n");

            var statusBeforeStage = await repo.RetrieveStatusAsync();
            Assert.True(statusBeforeStage.IsDirty);
            Assert.Contains(statusBeforeStage.Untracked, e => e.FilePath == jpFile);

            await repo.StageAsync(jpFile);
            var statusStaged = await repo.RetrieveStatusAsync();
            Assert.Contains(statusStaged.Added, e => e.FilePath == jpFile);

            // Unstage on unborn HEAD must work via git rm --cached fallback
            await repo.UnstageAsync(jpFile);
            var statusUnstaged = await repo.RetrieveStatusAsync();
            Assert.Empty(statusUnstaged.AllStaged);
            Assert.Contains(statusUnstaged.Untracked, e => e.FilePath == jpFile);

            await repo.StageAsync(jpFile);
            var sig = TempDirectory.DefaultSignature;
            var commit = await repo.CommitAsync("初回コミット\n\n日本語の詳細メッセージ", sig, sig);

            Assert.Equal("初回コミット", commit.MessageShort);
            Assert.Contains("日本語の詳細メッセージ", commit.Message);
            Assert.Equal(sig.Name, commit.Author.Name);
            Assert.Equal(sig.Email, commit.Author.Email);

            var commits = await repo.Commits.QueryByAsync();
            Assert.Single(commits);
            Assert.Equal(commit.Id, commits[0].Id);

            // Empty commit should throw EmptyCommitException by default
            await Assert.ThrowsAsync<EmptyCommitException>(() => repo.CommitAsync("Empty"));

            // Move & Remove
            await repo.Index.MoveAsync(jpFile, "moved.txt");
            await repo.CommitAsync("Move file", sig, sig);
            Assert.True(File.Exists(Path.Combine(temp.Path, "moved.txt")));

            await repo.Index.RemoveAsync(new[] { "moved.txt" });
            await repo.CommitAsync("Remove file", sig, sig);
            Assert.False(File.Exists(Path.Combine(temp.Path, "moved.txt")));
        }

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
            Assert.Throws<RepositoryNotFoundException>(() => new GitRepository(nested));
            var repo = GitRepository.OpenFrom(nested);
            Assert.Equal(root.WorkingDirectory, repo.WorkingDirectory);
            Assert.Equal(root.WorkingDirectory, discovered.WorkingDirectory);
            Assert.Equal(root.WorkingDirectory, new GitRepository(temp.Path).WorkingDirectory);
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
            Assert.Single(status.AllStaged);
            Assert.Empty(status.Staged);
            Assert.Equal(untracked, status.Untracked.Any());
            Assert.Equal(ignored, status.Ignored.Any());
        }
    }
}
