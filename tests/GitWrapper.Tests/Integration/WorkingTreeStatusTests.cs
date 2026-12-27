using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class WorkingTreeStatusTests
    {
        private const string JapanesePath = "ドキュメント/日本語ファイル.txt";

        [Fact]
        public async Task GetFileStatus_RejectsATrackedDirectoryBeforeAndAfterItIsMoved()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithJapaneseFileAsync(temp.Path);
            await repo.StageAllAsync();
            await repo.CommitAsync("base");
            const string directory = "ドキュメント";

            await Assert.ThrowsAsync<ArgumentException>("path", () => repo.GetFileStatusAsync(directory));
            Directory.Move(Path.Combine(temp.Path, directory), Path.Combine(temp.Path, "moved"));

            await Assert.ThrowsAsync<ArgumentException>("path", () => repo.GetFileStatusAsync(directory));
            Assert.Equal(FileStatus.DeletedFromWorkdir, await repo.GetFileStatusAsync(JapanesePath));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task GetFileStatus_MatchesTheExactWorktreeSpellingThroughoutTheFileLifecycle(bool ignoreCase)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.Config.SetAsync("core.ignorecase", ignoreCase ? "true" : "false");
            const string path = "Nested/Sub/Sample.txt";
            var directory = Directory.CreateDirectory(Path.Combine(temp.Path, "Nested", "Sub"));
            File.WriteAllText(Path.Combine(temp.Path, path), "initial");

            Assert.Equal(FileStatus.NewInWorkdir, await repo.GetFileStatusAsync(path));
            Assert.Equal(FileStatus.Nonexistent, await repo.GetFileStatusAsync("nested/Sub/Sample.txt"));
            Assert.Equal(FileStatus.Nonexistent, await repo.GetFileStatusAsync("Nested/sub/Sample.txt"));
            await repo.StageAsync(path);
            await repo.CommitAsync("initial");

            Assert.Equal(FileStatus.Unaltered, await repo.GetFileStatusAsync(path));
            Assert.Equal(FileStatus.Nonexistent, await repo.GetFileStatusAsync("Nested/Sub/sample.txt"));
            await Assert.ThrowsAsync<ArgumentException>("path", () => repo.GetFileStatusAsync("Nested/Sub"));
            Assert.Equal(FileStatus.Nonexistent, await repo.GetFileStatusAsync("nested/Sub"));

            directory.MoveTo(Path.Combine(temp.Path, "moved"));
            Assert.Equal(FileStatus.DeletedFromWorkdir, await repo.GetFileStatusAsync(path));
            Assert.Equal(FileStatus.Nonexistent, await repo.GetFileStatusAsync("nested/Sub/Sample.txt"));
            await Assert.ThrowsAsync<ArgumentException>("path", () => repo.GetFileStatusAsync("Nested/Sub"));
            Assert.Equal(FileStatus.Nonexistent, await repo.GetFileStatusAsync("nested/Sub"));
        }

        [Fact]
        public async Task GetFileStatus_RequiresTheExactParentForIgnoredFiles()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, ".gitignore"), "ignored.txt\n");
            var folder = Directory.CreateDirectory(Path.Combine(temp.Path, "Nested"));
            File.WriteAllText(Path.Combine(folder.FullName, "ignored.txt"), "data");

            Assert.Equal(FileStatus.Ignored, await repo.GetFileStatusAsync("Nested/ignored.txt"));
            Assert.Equal(FileStatus.Nonexistent, await repo.GetFileStatusAsync("nested/ignored.txt"));
        }

        [Fact]
        public async Task GetFileStatus_ReportsTheFileReplacingATrackedDirectory()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithJapaneseFileAsync(temp.Path);
            await repo.StageAllAsync();
            await repo.CommitAsync("base");
            var directory = Path.Combine(temp.Path, "ドキュメント");
            Directory.Move(directory, Path.Combine(temp.Path, "moved"));
            File.WriteAllText(directory, "replacement");

            Assert.Equal(FileStatus.NewInWorkdir, await repo.GetFileStatusAsync("ドキュメント"));
        }

        [Fact]
        public async Task GetFileStatus_MatchesLiteralPathAliasesInStatusAndIndexOutput()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithJapaneseFileAsync(temp.Path);
            var relative = Path.Combine(".", "ドキュメント", "日本語ファイル.txt");
            Assert.Equal(FileStatus.NewInWorkdir, await repo.GetFileStatusAsync(relative));
            await repo.StageAllAsync();
            await repo.CommitAsync("base");

            Assert.Equal(FileStatus.Unaltered, await repo.GetFileStatusAsync(relative));
            Assert.Equal(FileStatus.Unaltered, repo.GetFileStatus(Path.Combine(temp.Path, JapanesePath)));
        }

        [Fact]
        public async Task JapanesePath_StageAndUnstageBeforeFirstCommit()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithJapaneseFileAsync(temp.Path);

            var before = await repo.RetrieveStatusAsync();
            Assert.True(before.IsDirty);
            Assert.Contains(before.Untracked, e => e.FilePath == JapanesePath);

            await repo.StageAsync(JapanesePath);
            Assert.Contains((await repo.RetrieveStatusAsync()).Added, e => e.FilePath == JapanesePath);

            await repo.UnstageAsync(JapanesePath);
            var after = await repo.RetrieveStatusAsync();
            Assert.Empty(after.AllStaged);
            Assert.Contains(after.Untracked, e => e.FilePath == JapanesePath);
        }

        [Fact]
        public async Task Commit_PreservesJapaneseMessageAndAuthorInHistory()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithJapaneseFileAsync(temp.Path);
            await repo.StageAsync(JapanesePath);
            var sig = TempDirectory.DefaultSignature;
            var commit = await repo.CommitAsync("初回コミット\n\n日本語の詳細メッセージ", sig, sig);

            Assert.Equal("初回コミット", commit.MessageShort);
            Assert.Contains("日本語の詳細メッセージ", commit.Message);
            Assert.Equal(sig.Name, commit.Author.Name);
            Assert.Equal(sig.Email, commit.Author.Email);

            var logged = Assert.Single(await repo.Commits.QueryByAsync());
            Assert.Equal(commit.Id, logged.Id);
            Assert.Equal(commit.Message, logged.Message);
        }

        [Fact]
        public async Task Commit_RejectsEmptyChangesByDefault()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithJapaneseFileAsync(temp.Path);
            await repo.StageAsync(JapanesePath);
            await repo.CommitAsync("Initial");

            await Assert.ThrowsAsync<EmptyCommitException>(() => repo.CommitAsync("Empty"));
        }

        [Fact]
        public async Task JapanesePath_MoveAndRemoveUpdateWorkingTree()
        {
            using var temp = new TempDirectory();
            var repo = await CreateWithJapaneseFileAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            await repo.StageAsync(JapanesePath);
            await repo.CommitAsync("Initial", sig, sig);

            await repo.Index.MoveAsync(JapanesePath, "moved.txt");
            await repo.CommitAsync("Move file", sig, sig);
            Assert.True(File.Exists(Path.Combine(temp.Path, "moved.txt")));

            await repo.Index.RemoveAsync(new[] { "moved.txt" });
            await repo.CommitAsync("Remove file", sig, sig);
            Assert.False(File.Exists(Path.Combine(temp.Path, "moved.txt")));
        }

        private static async Task<GitRepository> CreateWithJapaneseFileAsync(string path)
        {
            var repo = await TempDirectory.CreateInitializedRepoAsync(path);
            var fullPath = Path.Combine(path, JapanesePath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, "こんにちは世界\nLine 2\n");
            return repo;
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
