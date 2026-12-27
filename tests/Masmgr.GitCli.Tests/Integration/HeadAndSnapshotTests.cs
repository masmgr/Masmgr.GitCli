using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class HeadAndSnapshotTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AmbiguousHeadTag_PreservesTheRealHeadAcrossQueries(bool detached)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var empty = new CommitOptions { AllowEmptyCommit = true };
            var tagged = await repo.CommitAsync("tagged", options: empty);
            var current = await repo.CommitAsync("current", options: empty);
            if (detached)
            {
                await repo.CheckoutAsync(current.Sha);
            }
            await repo.ExecuteRawAsync(new[] { "update-ref", "refs/tags/HEAD", tagged.Sha });

            var info = await repo.GetInfoAsync();
            var snapshot = await repo.GetSnapshotAsync();
            Assert.Equal(detached, info.IsHeadDetached);
            Assert.False(info.IsHeadUnborn);
            Assert.Equal(detached, snapshot.Info.IsHeadDetached);
            Assert.False(snapshot.Info.IsHeadUnborn);
            Assert.Equal(detached ? "HEAD" : "refs/heads/main", snapshot.Head!.CanonicalName);
            Assert.Equal(current.Id, snapshot.Head.TipId);
            Assert.Equal(current.Id, (await repo.GetHeadAsync())!.TipId);
            Assert.Equal(current.Id, (await repo.GetHeadCommitAsync())!.Id);
            Assert.Equal(current.Id, await repo.Commits.ResolveIdAsync("HEAD"));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task UnbornBranch_HasNoTipEvenWhenOtherRefsAreNamedHead(bool addTag, bool addBranch)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var other = await repo.CommitAsync("other", options: new CommitOptions { AllowEmptyCommit = true });
            if (addTag)
            {
                await repo.ExecuteRawAsync(new[] { "update-ref", "refs/tags/HEAD", other.Sha });
            }
            if (addBranch)
            {
                await repo.ExecuteRawAsync(new[] { "update-ref", "refs/heads/HEAD", other.Sha });
            }
            await repo.ExecuteRawAsync(new[] { "symbolic-ref", "HEAD", "refs/heads/empty" });

            Assert.True((await repo.GetInfoAsync()).IsHeadUnborn);
            var snapshot = await repo.GetSnapshotAsync();
            Assert.True(snapshot.Info.IsHeadUnborn);
            Assert.False(snapshot.Info.IsHeadDetached);
            Assert.Equal("refs/heads/empty", snapshot.Head!.CanonicalName);
            Assert.Null(snapshot.Head.TipId);
            Assert.Null(snapshot.Status!.HeadCommitId);
            Assert.Null((await repo.GetHeadAsync())!.TipId);
            Assert.Null(await repo.GetHeadCommitAsync());

            // Explicit revision arguments still follow Git's name lookup rules.
            if (addTag || addBranch)
            {
                Assert.Equal(other.Id, await repo.Commits.ResolveIdAsync("HEAD"));
                Assert.Equal(other.Id, (await repo.Commits.LookupAsync("HEAD"))!.Id);
            }
        }

        [Fact]
        public async Task UnbornBranch_IgnoresAnIndirectHeadAliasToAnotherLocalBranch()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("other", options: new CommitOptions { AllowEmptyCommit = true });
            await repo.ExecuteRawAsync(new[] { "symbolic-ref", "refs/heads/HEAD", "refs/heads/main" });
            await repo.ExecuteRawAsync(new[] { "symbolic-ref", "HEAD", "refs/heads/empty" });

            var snapshot = await repo.GetSnapshotAsync();
            Assert.True(snapshot.Info.IsHeadUnborn);
            Assert.Equal("refs/heads/empty", snapshot.Head!.CanonicalName);
            Assert.Null(snapshot.Head.TipId);
            Assert.Null(snapshot.Status!.HeadCommitId);
        }

        [Fact]
        public async Task BranchNames_DifferingByUnicodeSpaceKeepTheirOwnTips()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var empty = new CommitOptions { AllowEmptyCommit = true };
            var first = await repo.CommitAsync("first", options: empty);
            const string name = "main\u3000";
            await repo.CheckoutAsync(name, new CheckoutOptions { CreateBranch = true });
            var current = await repo.CommitAsync("second", options: empty);

            Assert.Equal(name, await repo.GetCurrentBranchNameAsync());
            var head = await repo.GetHeadAsync();
            Assert.True(head!.IsCurrentRepositoryHead);
            Assert.Equal("refs/heads/" + name, head.CanonicalName);
            Assert.Equal(current.Id, head.TipId);
            Assert.Equal(first.Id, (await repo.Branches.GetAsync("main"))!.TipId);
            Assert.Equal(name, (await repo.RetrieveStatusAsync()).BranchName);
            var snapshot = await repo.GetSnapshotAsync();
            Assert.Equal(head.CanonicalName, snapshot.Head!.CanonicalName);
            Assert.Equal(current.Id, snapshot.Head.TipId);
            Assert.Equal(name, Assert.Single(await repo.Worktrees.ListAsync()).BranchName);
        }

        [Theory]
        [InlineData("refs/remotes/origin/main")]
        [InlineData("refs/tags/backup")]
        public async Task NonLocalSymbolicHead_DoesNotInventALocalBranch(string target)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var tip = await repo.CommitAsync("initial", options: new CommitOptions { AllowEmptyCommit = true });
            await repo.ExecuteRawAsync(new[] { "update-ref", target, tip.Sha });
            await repo.ExecuteRawAsync(new[] { "symbolic-ref", "HEAD", target });

            var snapshot = await repo.GetSnapshotAsync();
            Assert.False((await repo.GetInfoAsync()).IsHeadDetached);
            Assert.False(snapshot.Info.IsHeadDetached);
            Assert.False(snapshot.Info.IsHeadUnborn);
            Assert.Null(await repo.GetCurrentBranchNameAsync());
            Assert.Null((await repo.RetrieveStatusAsync()).BranchName);
            Assert.Null(snapshot.Status!.BranchName);
            Assert.Equal("HEAD", snapshot.Head!.CanonicalName);
            Assert.Equal((await repo.GetHeadAsync())!.CanonicalName, snapshot.Head.CanonicalName);
            Assert.Equal(tip.Id, snapshot.Head.TipId);
            Assert.Equal(tip.Id, snapshot.Status.HeadCommitId);
        }

        [Theory]
        [InlineData("(detached)", false)]
        [InlineData("(detached)", true)]
        [InlineData("(NULL)", false)]
        [InlineData("(NULL)", true)]
        [InlineData("(null)", false)]
        [InlineData("(null)", true)]
        public async Task PorcelainMarkerAsBranchName_AgreesAcrossHeadQueries(string name, bool committed)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path, name);
            if (committed)
            {
                await repo.CommitAsync("initial", options: new CommitOptions { AllowEmptyCommit = true });
            }

            var snapshot = await repo.GetSnapshotAsync();
            Assert.False((await repo.GetInfoAsync()).IsHeadDetached);
            Assert.False(snapshot.Info.IsHeadDetached);
            Assert.Equal(!committed, snapshot.Info.IsHeadUnborn);
            Assert.Equal(name, await repo.GetCurrentBranchNameAsync());
            Assert.Equal("refs/heads/" + name, snapshot.Head!.CanonicalName);
            Assert.Equal((await repo.GetHeadAsync())!.CanonicalName, snapshot.Head.CanonicalName);
            Assert.Equal(name, snapshot.Status!.BranchName);
            Assert.Equal(name, (await repo.RetrieveStatusAsync()).BranchName);
            Assert.Equal(snapshot.Status.HeadCommitId, snapshot.Head.TipId);
        }

        [Fact]
        public async Task Snapshot_RefreshesHeadAndIdentityInFourCalls()
        {
            using var temp = new TempDirectory();
            Assert.False(GitRepository.TryOpenFrom(temp.Path, out var missing));
            Assert.Null(missing);
            Assert.Null(await GitRepository.TryOpenFromAsync(Path.Combine(temp.Path, "missing")));
            var initial = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "file.cs");
            File.WriteAllText(file, "one");
            initial.StageByPathSpec("*.cs");
            initial.UnstageByPathSpec("*.cs");
            Assert.Equal(FileStatus.NewInWorkdir, initial.GetFileStatus("file.cs"));
            initial.StageAll();
            var first = initial.Commit("initial");
            var calls = 0;
            var repo = await GitRepository.TryOpenFromAsync(file, new GitRepositoryOptions { CommandTracer = _ => calls++ });
            Assert.NotNull(repo);
            Assert.Equal(1, calls);
            calls = 0;
            var provider = Assert.IsAssignableFrom<IRepositorySnapshotProvider>(repo);
            var snapshot = await provider.GetSnapshotAsync();
            Assert.Equal(4, calls);
            Assert.Equal(first.Id, snapshot.Head!.TipId);
            Assert.False(snapshot.Status!.IsDirty);
            Assert.Equal("Test User", snapshot.DefaultSignature!.Name);
            initial.Config.Set("user.name", "New name");
            File.WriteAllText(file, "two");
            var refreshed = provider.GetSnapshot();
            Assert.True(refreshed.Status!.IsDirty);
            Assert.Equal("New name", refreshed.DefaultSignature!.Name);
            var commits = Assert.IsAssignableFrom<Operations.ICommitOperations>(repo.Commits);
            Assert.Equal(first.Id, Assert.Single(commits.GetRecent(1)).Id);
        }

        [Fact]
        public async Task Checkout_RestoresPathsAndReportsDetachedHead()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var file = Path.Combine(temp.Path, "file.txt");
            File.WriteAllText(file, "v1\n");
            await repo.StageAllAsync();
            var c1 = await repo.CommitAsync("C1", sig, sig);

            // CheckoutPathsAsync restores modified file from HEAD
            File.WriteAllText(file, "dirty\n");
            await repo.CheckoutPathsAsync("HEAD", new[] { "file.txt" });
            Assert.Equal("v1", File.ReadAllText(file).Trim());

            // Detached HEAD detection
            await repo.CheckoutAsync(c1.Sha);
            var detachedInfo = await repo.GetInfoAsync();
            Assert.True(detachedInfo.IsHeadDetached);
            var detachedHead = await repo.GetHeadAsync();
            Assert.Equal(c1.Id, detachedHead?.TipId);

            await repo.CheckoutAsync("main");
        }
    }
}
