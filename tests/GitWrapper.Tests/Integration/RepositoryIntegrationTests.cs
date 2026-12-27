using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class RepositoryIntegrationTests
    {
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
        public async Task BranchMergeConflictAndReset()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var filePath = Path.Combine(temp.Path, "shared.txt");
            File.WriteAllText(filePath, "base\n");
            await repo.StageAllAsync();
            var baseCommit = await repo.CommitAsync("Base", sig, sig);

            // Fast-forward merge
            await repo.CheckoutAsync("feature/ff", new CheckoutOptions { CreateBranch = true });
            File.WriteAllText(filePath, "base\nff-change\n");
            await repo.StageAllAsync();
            var ffCommit = await repo.CommitAsync("FF commit", sig, sig);

            await repo.CheckoutAsync("main");
            var ffResult = await repo.MergeAsync("feature/ff", sig);
            Assert.Equal(MergeStatus.FastForward, ffResult.Status);
            Assert.Equal(ffCommit.Id, ffResult.CommitId);

            // Conflicting merge
            await repo.Branches.AddAsync("feature/conflict");
            File.WriteAllText(filePath, "main-side\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Main edit", sig, sig);

            await repo.CheckoutAsync("feature/conflict");
            File.WriteAllText(filePath, "feature-side\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Feature edit", sig, sig);

            await repo.CheckoutAsync("main");
            var conflictResult = await repo.MergeAsync("feature/conflict", sig);
            Assert.Equal(MergeStatus.Conflicts, conflictResult.Status);
            Assert.True(conflictResult.HasConflicts);
            Assert.False(conflictResult.RequiresCommit);
            Assert.Equal(conflictResult.PreviousHeadId, conflictResult.ResultingHeadId);
            Assert.Null(conflictResult.CommitId);
            Assert.Contains("shared.txt", conflictResult.ConflictedFiles);

            await repo.AbortMergeAsync();
            var statusAfterAbort = await repo.RetrieveStatusAsync();
            Assert.False(statusAfterAbort.IsDirty);

            // Reset Hard back to baseCommit
            await repo.ResetAsync(ResetMode.Hard, baseCommit.Sha);
            var head = await repo.GetHeadAsync();
            Assert.Equal(baseCommit.Id, head?.TipId);
            Assert.Equal("base", File.ReadAllText(filePath).Trim());
        }

        [Fact]
        public async Task DiffTagStashAndConfig()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var filePath = Path.Combine(temp.Path, "code.cs");
            File.WriteAllText(filePath, "line1\nline2\n");
            await repo.StageAllAsync();
            var c1 = await repo.CommitAsync("C1", sig, sig);

            // Diff working tree
            File.WriteAllText(filePath, "line1\nline2-edited\nline3\n");
            var stats = await repo.Diff.CompareAsync();
            Assert.Single(stats.Files);
            Assert.Equal(2, stats.TotalLinesAdded);
            Assert.Equal(1, stats.TotalLinesDeleted);

            var patch = await repo.Diff.ComparePatchAsync();
            Assert.Contains("+line3", patch);

            // Stash push, list, pop
            var stash = await repo.Stashes.AddAsync("WIP edit");
            Assert.NotNull(stash);
            Assert.False((await repo.RetrieveStatusAsync()).IsDirty);

            var stashes = await repo.Stashes.ListAsync();
            Assert.Single(stashes);

            await repo.Stashes.PopAsync(0);
            Assert.True((await repo.RetrieveStatusAsync()).IsDirty);
            Assert.Empty(await repo.Stashes.ListAsync());

            await repo.StageAllAsync();
            var c2 = await repo.CommitAsync("C2", sig, sig);

            // Tags (lightweight & annotated)
            var t1 = await repo.Tags.AddAsync("v0.1.0", new TagOptions { Target = c1.Sha });
            Assert.False(t1.IsAnnotated);
            Assert.Equal(c1.Id, t1.TargetId);

            var t2 = await repo.Tags.AddAnnotatedAsync("v0.2.0", "Release 0.2.0", sig);
            Assert.True(t2.IsAnnotated);
            Assert.Equal(c2.Id, t2.TargetId);
            Assert.Contains("Release 0.2.0", t2.AnnotationMessage);

            await repo.Tags.RemoveAsync("v0.1.0");
            Assert.Single(await repo.Tags.ListAsync());

            // Config
            await repo.Config.SetAsync("custom.key", "custom-value", ConfigurationLevel.Local);
            Assert.Equal("custom-value", await repo.Config.GetAsync("custom.key", ConfigurationLevel.Local));
            await repo.Config.UnsetAsync("custom.key", ConfigurationLevel.Local);
            Assert.Null(await repo.Config.GetAsync("custom.key", ConfigurationLevel.Local));
        }

        [Fact]
        public async Task Network_ClonePushFetchPullAndNonFastForward()
        {
            using var temp = new TempDirectory();
            var barePath = Path.Combine(temp.Path, "remote.git");
            var cloneAPath = Path.Combine(temp.Path, "cloneA");
            var cloneBPath = Path.Combine(temp.Path, "cloneB");

            await GitRepository.InitAsync(barePath, new InitOptions { IsBare = true, InitialBranchName = "main" });

            var repoA = await GitRepository.CloneAsync(barePath, cloneAPath);
            await repoA.Config.SetAsync("user.name", "User A");
            await repoA.Config.SetAsync("user.email", "a@example.com");
            await repoA.Config.SetAsync("commit.gpgsign", "false");

            File.WriteAllText(Path.Combine(cloneAPath, "readme.md"), "hello\n");
            await repoA.StageAllAsync();
            await repoA.CommitAsync("Initial", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            await repoA.Network.PushAsync("origin", "HEAD:main", new PushOptions { SetUpstream = true });

            var remoteRefs = await repoA.Network.ListReferencesAsync("origin");
            Assert.True(remoteRefs.ContainsKey("refs/heads/main"));

            var repoB = await GitRepository.CloneAsync(barePath, cloneBPath);
            await repoB.Config.SetAsync("user.name", "User B");
            await repoB.Config.SetAsync("user.email", "b@example.com");
            await repoB.Config.SetAsync("commit.gpgsign", "false");

            // Push from A, then pull in B
            File.WriteAllText(Path.Combine(cloneAPath, "a.txt"), "from A\n");
            await repoA.StageAllAsync();
            await repoA.CommitAsync("Commit A", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            await repoA.Network.PushAsync("origin", "main");

            await repoB.Network.FetchAsync("origin");
            var pullResult = await repoB.Network.PullAsync("origin", "main");
            Assert.Equal(MergeStatus.FastForward, pullResult.Status);
            Assert.True(File.Exists(Path.Combine(cloneBPath, "a.txt")));

            // Diverge A and B to trigger NonFastForwardException
            File.WriteAllText(Path.Combine(cloneAPath, "a2.txt"), "A2\n");
            await repoA.StageAllAsync();
            await repoA.CommitAsync("A2", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            await repoA.Network.PushAsync("origin", "main");

            File.WriteAllText(Path.Combine(cloneBPath, "b2.txt"), "B2\n");
            await repoB.StageAllAsync();
            await repoB.CommitAsync("B2", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);

            await Assert.ThrowsAsync<NonFastForwardException>(() => repoB.Network.PushAsync("origin", "main"));
        }

        [Fact]
        public void SyncWrappers_DoNotDeadlockUnderSingleThreadedSynchronizationContext()
        {
            using var temp = new TempDirectory();
            var completed = new ManualResetEventSlim(false);
            Exception? captured = null;

            var thread = new Thread(() =>
            {
                var ctx = new SingleThreadedSyncContext();
                SynchronizationContext.SetSynchronizationContext(ctx);
                try
                {
                    var repo = GitRepository.Init(temp.Path, new InitOptions { InitialBranchName = "main" });
                    repo.Config.Set("user.name", "Sync User");
                    repo.Config.Set("user.email", "sync@example.com");
                    repo.Config.Set("commit.gpgsign", "false");

                    File.WriteAllText(Path.Combine(temp.Path, "sync.txt"), "sync test\n");
                    repo.Stage("sync.txt");
                    var commit = repo.Commit("Sync commit", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
                    var status = repo.RetrieveStatus();

                    Assert.NotNull(commit);
                    Assert.False(status.IsDirty);
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
                finally
                {
                    completed.Set();
                }
            });

            thread.IsBackground = true;
            thread.Start();

            Assert.True(completed.Wait(TimeSpan.FromSeconds(15)), "Sync wrapper deadlocked under SynchronizationContext!");
            if (captured != null)
            {
                throw captured;
            }
        }

        private sealed class SingleThreadedSyncContext : SynchronizationContext
        {
            private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();

            public override void Post(SendOrPostCallback d, object? state)
            {
                // Intentionally never pumped to prove SyncRunner does not depend on posting back to the blocked thread.
                _queue.Enqueue((d, state));
            }
        }
    }
}
