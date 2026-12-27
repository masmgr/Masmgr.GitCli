using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class RepositoryAvailabilityTests
    {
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
    }
}
