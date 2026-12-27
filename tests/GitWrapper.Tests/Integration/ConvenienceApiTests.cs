using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class ConvenienceApiTests
    {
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
        public async Task HistoryAndDiff_AcceptCommitIdsAndLiteralPaths()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            const string path = "file[1].txt";
            File.WriteAllText(Path.Combine(temp.Path, path), "first");
            File.WriteAllText(Path.Combine(temp.Path, "old"), "old");
            repo.Stage(path, "old");
            repo.Unstage(path, "old");
            Assert.Empty(repo.RetrieveStatus().AllStaged);
            await repo.Index.StageAsync(path, "old");
            var initial = repo.Commit("first");
            File.WriteAllText(Path.Combine(temp.Path, "file1.txt"), "other");
            repo.Stage("file1.txt");
            var other = repo.Commit("other");
            File.WriteAllText(Path.Combine(temp.Path, path), "last");
            File.WriteAllText(Path.Combine(temp.Path, "new"), "new");
            await repo.StageAsync(path, "new");
            await repo.Index.UnstageAsync(path, "new");
            repo.Index.Stage(path, "new");
            repo.Index.Remove("old");
            var last = repo.Commit("last");
            var summary = Assert.Single(repo.Commits.QuerySummaries(new LogOptions { MaxCount = 1 }));
            Assert.Equal(last.Sha, summary.Sha);
            Assert.Empty(repo.Commits.GetRecent(0));
            Assert.Equal(last.Id, Assert.Single(await repo.Commits.GetRecentAsync(1)).Id);
            Assert.Equal(new[] { last.Id, other.Id }, repo.Commits.GetRange(initial, summary).Select(x => x.Id));
            Assert.Equal(last.Id, Assert.Single(await repo.Commits.GetRangeAsync("HEAD~1", "HEAD")).Id);
            Assert.Equal(new[] { last.Id, initial.Id }, repo.Commits.GetFileHistory(path).Select(x => x.Id));
            var filter = new DiffOptions { ChangeKinds = DiffFilter.Added | DiffFilter.Modified };
            Assert.Equal(new[] { path, "new" }, await repo.Diff.CompareFileNamesAsync(other.Id, summary, filter));
            Assert.Equal(3, repo.Diff.Compare(other, last).Files.Count);
            Assert.Equal(3, repo.Diff.CompareRaw(other.Id, last.Id).Count);
            Assert.Equal(3, repo.Diff.CompareFileChanges(other, last).Count);
            Assert.Contains("last", repo.Diff.ComparePatch(other, last), StringComparison.Ordinal);
            Assert.Empty(repo.Diff.CompareFileNames(last));
            Assert.Equal("first", repo.Objects.ReadFileText(initial, path));
            Assert.Equal("last", await repo.Objects.ReadFileTextAsync(summary, path));
            Assert.Contains(path, repo.Objects.ListTree(initial.Id));
            using var output = new MemoryStream();
            Assert.True(repo.Objects.CopyFileToStream(last, path, output));
            Assert.Equal(repo.Objects.ReadFileBytes(last.Id, path), output.ToArray());
            Assert.Equal(output.ToArray(), repo.Objects.ReadFilesBatch(last, new[] { path })[path]);
            await repo.Index.RemoveAsync("new", removeFromWorkingDirectory: false);
            Assert.True(File.Exists(Path.Combine(temp.Path, "new")));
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
