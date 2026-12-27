using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LibGit2Sharp;
using Masmgr.GitCli.Tests.Integration;
using Xunit;

namespace Masmgr.GitCli.CompatibilityTests
{
    public class RepositoryCompatibilityTests
    {
        [Fact]
        public async Task OpeningAndDiscovery_RequireOptInToAncestorSearch()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var nested = Directory.CreateDirectory(Path.Combine(temp.Path, "sub")).FullName;
            Assert.Equal(Repository.IsValid(nested), GitRepository.IsValid(nested));
            Assert.Equal(Repository.IsValid(temp.Path), GitRepository.IsValid(temp.Path));
            Assert.Throws<RepositoryNotFoundException>(() => new Repository(nested));
            Assert.Throws<Exceptions.RepositoryNotFoundException>(() => new GitRepository(nested));
            using var legacy = new Repository(Repository.Discover(nested));
            Assert.True(legacy.Info.IsHeadUnborn);
            Assert.True(repo.GetInfo().IsHeadUnborn);
            Assert.Equal(legacy.Head.FriendlyName, repo.GetHead()!.FriendlyName);
            Assert.Equal(temp.Path, GitRepository.OpenFrom(nested).WorkingDirectory);
            Assert.Null(repo.GetHeadCommit());
            Assert.True(GitRepository.TryOpenFrom(nested, out var opened));
            var snapshot = await opened!.GetSnapshotAsync();
            Assert.Equal(legacy.Info.IsHeadUnborn, snapshot.Info.IsHeadUnborn);
            Assert.Equal(legacy.Head.FriendlyName, snapshot.Head!.FriendlyName);
        }

        [Fact]
        public async Task Status_SeparatesStagedModificationsFromAdditionsAndDeletions()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            void Write(string name, string text) => File.WriteAllText(Path.Combine(temp.Path, name), text);
            Write("modify", "before");
            Write("delete", "removed");
            Write(".gitignore", "*.log\n");
            repo.StageAll();
            repo.Commit("base");
            Write("modify", "after");
            Write("日本語.txt", "new");
            File.Delete(Path.Combine(temp.Path, "delete"));
            repo.StageAll();
            Write("ignored.log", "ignored");
            Write("untracked", "untracked");
            Write("modify", "changed again");
            using var legacy = new Repository(temp.Path);
            var expected = legacy.RetrieveStatus();
            var actual = await repo.RetrieveStatusAsync();
            Assert.Equal(expected.IsDirty, actual.IsDirty);
            Assert.Equal(expected.Added.Select(x => x.FilePath), actual.Added.Select(x => x.FilePath));
            Assert.Equal(expected.Removed.Select(x => x.FilePath), actual.Removed.Select(x => x.FilePath));
            Assert.Equal(expected.Staged.Select(x => x.FilePath), actual.Staged.Select(x => x.FilePath));
            Assert.Equal(expected.Modified.Select(x => x.FilePath), actual.Modified.Select(x => x.FilePath));
            Assert.Equal(expected.Untracked.Select(x => x.FilePath), actual.Untracked.Select(x => x.FilePath));
            Assert.Equal(expected.Ignored.Select(x => x.FilePath), actual.Ignored.Select(x => x.FilePath));
            Assert.Single(actual.Ignored);
            Assert.Empty(repo.RetrieveStatus(new Options.StatusOptions { IncludeIgnored = false }).Ignored);
            Assert.Equal("modify", Assert.Single(actual.Staged).FilePath);
            var combined = actual.Added.Concat(actual.Staged).Concat(actual.Removed);
            Assert.Equal(3, actual.AllStaged.Count());
            Assert.Equal(actual.AllStaged.OrderBy(x => x.FilePath, StringComparer.Ordinal),
                combined.OrderBy(x => x.FilePath, StringComparer.Ordinal));
        }

        [Fact]
        public async Task IgnoredOnly_IsVisibleButClean()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, ".gitignore"), "ignored.txt\n");
            repo.StageAll();
            repo.Commit("ignore generated file");
            File.WriteAllText(Path.Combine(temp.Path, "ignored.txt"), "generated");
            using var legacy = new Repository(temp.Path);
            var expected = legacy.RetrieveStatus();
            var actual = repo.RetrieveStatus();
            Assert.Equal(Assert.Single(expected.Ignored).FilePath, Assert.Single(actual.Ignored).FilePath);
            Assert.Equal(expected.IsDirty, actual.IsDirty);
            Assert.False(actual.IsDirty);
            Assert.Empty(actual.AllStaged);
        }

        [Fact]
        public async Task RenameAndDiff_ExposeBothPaths()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, "before.txt"), "same");
            repo.StageAll();
            var first = repo.Commit("first");
            repo.Index.Move("before.txt", "after.txt");
            using var legacy = new Repository(temp.Path);
            var expected = legacy.RetrieveStatus();
            var current = repo.RetrieveStatus();
            Assert.Equal(expected.RenamedInIndex.Select(x => x.FilePath), current.RenamedInIndex.Select(x => x.FilePath));
            Assert.Equal("after.txt", Assert.Single(current.AllStaged).FilePath);
            var second = repo.Commit("rename");
            var diff = legacy.Diff.Compare<TreeChanges>(legacy.Lookup<Commit>(first.Sha).Tree,
                legacy.Lookup<Commit>(second.Sha).Tree, new CompareOptions { Similarity = SimilarityOptions.Renames });
            var entry = Assert.Single(repo.Diff.CompareFileChanges(first, second,
                new Options.DiffOptions { RenameDetection = Options.RenameDetectionMode.Renames }));
            Assert.Equal(Assert.Single(diff.Renamed).OldPath, entry.OldPath);
            Assert.Equal(Assert.Single(diff.Renamed).Path, entry.Path);
        }

        [Theory]
        [InlineData("subject\n\n日本語\n")]
        [InlineData("subject\n\nbody\n\n\n")]
        [InlineData("no final newline")]
        public async Task Commit_PreservesMessageIdentityAndTime(string message)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            var commit = repo.Commit(message, sig, sig, new Options.CommitOptions { AllowEmptyCommit = true, PrettifyMessage = false });
            using var legacy = new Repository(temp.Path);
            var expected = legacy.Head.Tip;
            Assert.Equal(expected.Sha, commit.Sha);
            Assert.Equal(expected.Author.Name, commit.Author.Name);
            Assert.Equal(expected.Author.Email, commit.Author.Email);
            Assert.Equal(expected.Author.When, commit.Author.When);
            Assert.Equal(expected.Author.When.Offset, commit.Author.When.Offset);
            Assert.Equal(expected.MessageShort, commit.MessageShort);
            Assert.Equal(expected.Message, commit.Message);
            Assert.Equal(expected.Message, repo.LookupCommit("HEAD")!.Message);
            Assert.Equal(expected.Message, Assert.Single(repo.Commits.QueryBy()).Message);
            var streamed = new System.Collections.Generic.List<string>();
            await foreach (var item in repo.Commits.StreamAsync())
            {
                streamed.Add(item.Message);
            }
            Assert.Equal(expected.Message, Assert.Single(streamed));
        }

        [Fact]
        public async Task AnnotatedTagDetachedHeadAndBinaryBlob_Agree()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            const string name = "画像.bin";
            File.WriteAllBytes(Path.Combine(temp.Path, name), new byte[] { 0, 255, 128, 42 });
            repo.Stage(name);
            var first = repo.Commit("binary");
            repo.Tags.AddAnnotated("v1", "release", first);
            repo.Commit("second", options: new Options.CommitOptions { AllowEmptyCommit = true });
            repo.Checkout(first);
            using var legacy = new Repository(temp.Path);
            Assert.Equal(legacy.Info.IsHeadDetached, repo.GetInfo().IsHeadDetached);
            Assert.True(legacy.Info.IsHeadDetached);
            var snapshot = repo.GetSnapshot();
            Assert.True(snapshot.Info.IsHeadDetached);
            Assert.Equal(legacy.Head.Tip.Sha, snapshot.Head!.TipId!.Sha);
            Assert.Throws<InvalidOperationException>(() => repo.Network.PushCurrentBranch("origin"));
            Assert.Throws<InvalidOperationException>(() => repo.Network.PullCurrentBranch());
            // LibGit2Sharp needs an explicit peel for an annotated tag in Lookup<Commit>.
            Assert.Null(legacy.Lookup<Commit>("v1"));
            var expected = legacy.Lookup<Commit>("v1^{commit}");
            Assert.NotNull(expected);
            var actual = repo.LookupCommit("v1");
            Assert.NotNull(actual);
            Assert.Equal(expected.Sha, actual.Sha);
            Assert.Equal(expected.Sha, repo.Commits.ResolveId("v1")!.Sha);
            Assert.Equal(expected.Sha, repo.Tags.Get("v1")!.TargetId.Sha);
            using var stream = ((Blob)expected[name].Target).GetContentStream();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            Assert.Equal(buffer.ToArray(), repo.Objects.ReadFileBytes(first, name));
        }

        [Fact]
        public async Task FileStatus_MatchesLiteralPathsAndMissingFiles()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            void Write(string path, string value) => File.WriteAllText(Path.Combine(temp.Path, path), value);
            Write(".gitignore", "*.tmp\n");
            Write("a[1].txt", "base");
            Write("gone", "base");
            repo.StageAll();
            repo.Commit("base");
            Write("a[1].txt", "index");
            repo.Stage("a[1].txt");
            Write("a[1].txt", "worktree");
            Write("a1.txt", "untracked");
            Write("ignored.tmp", "ignored");
            File.Delete(Path.Combine(temp.Path, "gone"));
            using var legacy = new Repository(temp.Path);
            foreach (var path in new[] { ".gitignore", "a[1].txt", "a1.txt", "missing", "ignored.tmp", "gone" })
            {
                Assert.Equal(legacy.RetrieveStatus(path).ToString(), (await repo.GetFileStatusAsync(path)).ToString());
            }
        }

        [Fact]
        public async Task PathSpec_StagesAndUnstagesTheSameFilesAsCommands()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            repo.Commit("base", options: new Options.CommitOptions { AllowEmptyCommit = true });
            foreach (var path in new[] { "one.cs", "two.cs", "notes.txt" })
            {
                File.WriteAllText(Path.Combine(temp.Path, path), path);
            }

            using var legacy = new Repository(temp.Path);
            Commands.Stage(legacy, "*.cs");
            var expected = legacy.RetrieveStatus().Added.Select(e => e.FilePath).ToArray();
            Assert.Equal(2, expected.Length);
            Commands.Unstage(legacy, "*.cs");
            Assert.Empty(repo.RetrieveStatus().Added);
            await repo.StageByPathSpecAsync("*.cs");
            Assert.Equal(expected, repo.RetrieveStatus().Added.Select(e => e.FilePath));
            repo.UnstageByPathSpec("*.cs");
            Assert.Empty(legacy.RetrieveStatus().Added);
        }

        [Fact]
        public async Task CurrentBranch_TracksExplicitRemoteAndPullsFromDifferentlyNamedBranch()
        {
            using var temp = new TempDirectory();
            using var remote = new TempDirectory();
            using var other = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await GitRepository.InitAsync(remote.Path, new Options.InitOptions { IsBare = true, InitialBranchName = "main" });
            repo.Remotes.Add("team", remote.Path);
            Assert.Throws<InvalidOperationException>(() => repo.Network.PushCurrentBranch("team"));
            var empty = new Options.CommitOptions { AllowEmptyCommit = true };
            repo.Commit("first", options: empty);
            Assert.Throws<InvalidOperationException>(() => repo.Network.PushCurrentBranch());
            Assert.Throws<InvalidOperationException>(() => repo.Network.PullCurrentBranch());
            await repo.Network.PushCurrentBranchAsync("team", new Options.PushOptions { SetUpstream = true });
            using (var legacy = new Repository(temp.Path))
            {
                Assert.Equal(legacy.Head.TrackedBranch.FriendlyName, repo.GetSnapshot().Head!.TrackedBranchName);
                Assert.Equal("team/main", legacy.Head.TrackedBranch.FriendlyName);
            }

            var clone = GitRepository.Clone(remote.Path, other.Path);
            clone.Checkout("local", new Options.CheckoutOptions { CreateBranch = true });
            clone.Branches.SetUpstream("local", "origin/main");
            var next = repo.Commit("next", options: empty);
            repo.Network.Push(repo.GetHead()!);
            await clone.Network.PullCurrentBranchAsync(TempDirectory.DefaultSignature);
            using var updated = new Repository(other.Path);
            Assert.Equal(next.Sha, updated.Head.Tip.Sha);
            Assert.Equal(updated.Head.TrackedBranch.FriendlyName, clone.GetHead()!.TrackedBranchName);
            var third = clone.Commit("third", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature, empty);
            clone.Network.PushCurrentBranch();
            using var published = new Repository(remote.Path);
            Assert.Equal(third.Sha, published.Branches["main"].Tip.Sha);
            Assert.Null(published.Branches["local"]);
        }

        [Fact]
        public async Task ConflictedMerge_ReportsSamePaths()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            void Save(string value)
            {
                File.WriteAllText(Path.Combine(temp.Path, "conflict.txt"), value);
                repo.StageAll();
                repo.Commit(value);
            }

            Save("base");
            repo.Checkout("topic", new Options.CheckoutOptions { CreateBranch = true });
            Save("topic");
            repo.Checkout("main");
            Save("main");
            var result = repo.Merge("topic");
            using var legacy = new Repository(temp.Path);
            Assert.True(result.HasConflicts);
            Assert.Equal(legacy.RetrieveStatus("conflict.txt").ToString(), repo.GetFileStatus("conflict.txt").ToString());
            var conflicts = legacy.RetrieveStatus().Where(e => e.State.HasFlag(FileStatus.Conflicted));
            Assert.Equal(conflicts.Select(e => e.FilePath), result.ConflictedFiles);
            Assert.Equal(result.ConflictedFiles, repo.RetrieveStatus().Conflicted.Select(e => e.FilePath));
        }
    }
}
