using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class ConvenienceApiTests
    {
        private const string LiteralPath = "file[1].txt";

        [Fact]
        public async Task HeadQueries_DistinguishUnbornAttachedAndDetached()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path, "topic/start");
            Assert.Equal("topic/start", repo.GetCurrentBranchName());
            Assert.Null(await repo.GetHeadCommitAsync());
            Assert.Empty(repo.Commits.GetRecent(5));
            Assert.Empty(await repo.Commits.GetFileHistoryAsync("file"));
            File.WriteAllText(Path.Combine(temp.Path, "file"), "initial");
            repo.Stage("file");
            var initial = repo.Commit("initial");
            var branch = repo.GetHead()!;
            Assert.Equal(initial.Id, branch.TipId);
            Assert.Equal(initial.Id, repo.GetHeadCommit()!.Id);
            Assert.Equal(initial.Id, (await repo.LookupCommitAsync("topic/start"))!.Id);
            Assert.Null(repo.LookupCommit("missing"));
            await repo.CheckoutAsync(initial);
            Assert.Null(await repo.GetCurrentBranchNameAsync());
            var detached = repo.GetHead()!;
            Assert.Equal("HEAD", detached.CanonicalName);
            Assert.Equal(initial.Id, detached.TipId);
            repo.Checkout(branch);
            Assert.Equal("topic/start", await repo.GetCurrentBranchNameAsync());
            repo.Checkout(detached);
            Assert.Null(repo.GetCurrentBranchName());
            Assert.Equal(initial.Id, repo.GetHeadCommit()!.Id);
        }

        [Fact]
        public async Task Identity_UsesEffectiveConfigAndPreservesOffset()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var expected = TempDirectory.DefaultSignature;
            Assert.Equal(expected, repo.Config.BuildSignature(expected.When));
            var configured = await repo.GetDefaultSignatureAsync();
            Assert.NotNull(configured);
            Assert.Equal(expected.Name, configured.Name);
            Assert.Equal(expected.Email, configured.Email);
            repo.Config.Set("user.name", "日本語 名前");
            var signature = await repo.Config.BuildSignatureAsync(expected.When);
            Assert.NotNull(signature);
            Assert.Equal("日本語 名前", signature.Name);
            Assert.Equal(expected.When.Offset, signature.When.Offset);
            repo.Config.Set("user.email", "");
            Assert.Null(repo.GetDefaultSignature());
        }

        [Fact]
        public async Task Index_StagesAndUnstagesMultipleLiteralPathsAndCanKeepWorkingFiles()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, LiteralPath), "first");
            File.WriteAllText(Path.Combine(temp.Path, "new"), "new");

            repo.Stage(LiteralPath, "new");
            Assert.Equal(new[] { LiteralPath, "new" }, repo.RetrieveStatus().AllStaged.Select(entry => entry.FilePath));
            repo.Unstage(LiteralPath, "new");
            Assert.Empty(repo.RetrieveStatus().AllStaged);
            await repo.StageAsync(LiteralPath, "new");
            await repo.Index.UnstageAsync(LiteralPath, "new");
            Assert.Empty(repo.RetrieveStatus().AllStaged);
            repo.Index.Stage(LiteralPath, "new");
            repo.Commit("first");

            await repo.Index.RemoveAsync("new", removeFromWorkingDirectory: false);
            Assert.Equal("new", Assert.Single(repo.RetrieveStatus().Removed).FilePath);
            Assert.True(File.Exists(Path.Combine(temp.Path, "new")));
        }

        [Fact]
        public async Task History_AcceptsCommitReferencesAndIgnoresGlobMatchesForLiteralPaths()
        {
            using var temp = new TempDirectory();
            var (repo, initial, other, last) = await CreateHistoryAsync(temp.Path);

            var summary = Assert.Single(repo.Commits.QuerySummaries(new LogOptions { MaxCount = 1 }));
            Assert.Equal(last.Sha, summary.Sha);
            Assert.Empty(repo.Commits.GetRecent(0));
            Assert.Equal(last.Id, Assert.Single(await repo.Commits.GetRecentAsync(1)).Id);
            Assert.Equal(new[] { last.Id, other.Id }, repo.Commits.GetRange(initial, summary).Select(x => x.Id));
            Assert.Equal(last.Id, Assert.Single(await repo.Commits.GetRangeAsync("HEAD~1", "HEAD")).Id);
            Assert.Equal(new[] { last.Id, initial.Id }, repo.Commits.GetFileHistory(LiteralPath).Select(x => x.Id));
        }

        [Fact]
        public async Task Diff_AcceptsCommitIdsAndSummariesAndFiltersChangeKinds()
        {
            using var temp = new TempDirectory();
            var (repo, _, other, last) = await CreateHistoryAsync(temp.Path);
            var summary = Assert.Single(repo.Commits.QuerySummaries(new LogOptions { MaxCount = 1 }));

            var filter = new DiffOptions { ChangeKinds = DiffFilter.Added | DiffFilter.Modified };
            Assert.Equal(new[] { LiteralPath, "new" }, await repo.Diff.CompareFileNamesAsync(other.Id, summary, filter));
            Assert.Equal(3, repo.Diff.Compare(other, last).Files.Count);
            Assert.Equal(3, repo.Diff.CompareRaw(other.Id, last.Id).Count);
            Assert.Equal(3, repo.Diff.CompareFileChanges(other, last).Count);
            Assert.Contains("last", repo.Diff.ComparePatch(other, last), StringComparison.Ordinal);
            Assert.Empty(repo.Diff.CompareFileNames(last));
        }

        [Fact]
        public async Task Objects_ReadLiteralPathsFromCommitReferences()
        {
            using var temp = new TempDirectory();
            var (repo, initial, _, last) = await CreateHistoryAsync(temp.Path);
            var summary = Assert.Single(repo.Commits.QuerySummaries(new LogOptions { MaxCount = 1 }));

            Assert.Equal("first", repo.Objects.ReadFileText(initial, LiteralPath));
            Assert.Equal("last", await repo.Objects.ReadFileTextAsync(summary, LiteralPath));
            Assert.Contains(LiteralPath, repo.Objects.ListTree(initial.Id));
            using var output = new MemoryStream();
            Assert.True(repo.Objects.CopyFileToStream(last, LiteralPath, output));
            Assert.Equal(repo.Objects.ReadFileBytes(last.Id, LiteralPath), output.ToArray());
            Assert.Equal(output.ToArray(), repo.Objects.ReadFilesBatch(last, new[] { LiteralPath })[LiteralPath]);
        }

        private static async Task<(GitRepository Repo, Commit Initial, Commit Other, Commit Last)> CreateHistoryAsync(string root)
        {
            var repo = await TempDirectory.CreateInitializedRepoAsync(root);
            File.WriteAllText(Path.Combine(root, LiteralPath), "first");
            File.WriteAllText(Path.Combine(root, "old"), "old");
            await repo.Index.StageAsync(LiteralPath, "old");
            var initial = repo.Commit("first");

            // If treated as a glob, file[1].txt would match this different file.
            File.WriteAllText(Path.Combine(root, "file1.txt"), "other");
            repo.Stage("file1.txt");
            var other = repo.Commit("other");

            File.WriteAllText(Path.Combine(root, LiteralPath), "last");
            File.WriteAllText(Path.Combine(root, "new"), "new");
            repo.Index.Stage(LiteralPath, "new");
            repo.Index.Remove("old");
            var last = repo.Commit("last");
            return (repo, initial, other, last);
        }

        [Fact]
        public async Task TypedOperations_UseLiveBranchAndPinnedCommit()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "file");
            File.WriteAllText(file, "base");
            repo.StageAll();
            var initial = repo.Commit("base");
            var main = repo.GetHead()!;
            var topic = await repo.Branches.AddAsync("topic", initial);
            repo.Checkout(topic);
            File.WriteAllText(file, "next");
            repo.Stage("file");
            var next = repo.Commit("next");
            Assert.Equal(initial.Id, repo.Tags.Add("start", initial).TargetId);
            Assert.Equal(next.Id, (await repo.Tags.AddAnnotatedAsync("end", "message", next.Id)).TargetId);
            await repo.CheckoutAsync(main);
            Assert.Equal(MergeStatus.FastForward, repo.Merge(topic).Status);
            Assert.Equal(next.Id, repo.GetHeadCommit()!.Id);
            await repo.ResetAsync(ResetMode.Hard, initial.Id);
            Assert.Equal(MergeStatus.FastForward, (await repo.MergeAsync(next)).Status);
            repo.Reset(ResetMode.Hard, initial);
            Assert.Equal(MergeStatus.Committed, repo.CherryPick(next).Status);
            Assert.Equal(MergeStatus.Committed, (await repo.RevertAsync(repo.GetHeadCommit()!.Id)).Status);
            Assert.Equal("base", File.ReadAllText(file));
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                repo.Diff.CompareAsync(initial, next, cancellationToken: cancelled.Token));
        }
    }
}
