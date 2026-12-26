using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class ExtendedFeatureIntegrationTests
    {
        [Fact]
        public async Task BlameCherryPickRevertRebaseAndClean_WorkEndToEnd()
        {
            using var temp = new TempDirectory();
            var traces = new ConcurrentBag<GitCommandTrace>();
            var repoOpts = new GitRepositoryOptions { CommandTracer = t => traces.Add(t) };

            var repo = await GitRepository.InitAsync(temp.Path, new InitOptions { InitialBranchName = "main" }, repoOpts);
            await repo.Config.SetAsync("user.name", "Main User");
            await repo.Config.SetAsync("user.email", "main@example.com");
            await repo.Config.SetAsync("commit.gpgsign", "false");

            var alice = new Signature("Alice", "alice@example.com", new DateTimeOffset(2026, 2, 1, 10, 0, 0, TimeSpan.Zero));
            var bob = new Signature("Bob", "bob@example.com", new DateTimeOffset(2026, 2, 2, 10, 0, 0, TimeSpan.Zero));

            var file = Path.Combine(temp.Path, "notes.txt");
            File.WriteAllText(file, "line1\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Alice adds line1", alice, alice);

            File.WriteAllText(file, "line1\nline2\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Bob adds line2", bob, bob);

            // Blame full and line-range
            var blameAll = await repo.BlameAsync("notes.txt");
            Assert.Equal(2, blameAll.Count);
            Assert.Equal("Alice", blameAll[0].Author.Name);
            Assert.Equal("line1", blameAll[0].LineContent);
            Assert.Equal("Bob", blameAll[1].Author.Name);
            Assert.Equal("line2", blameAll[1].LineContent);

            var blameRange = await repo.BlameAsync("notes.txt", new BlameOptions { StartLine = 2, EndLine = 2 });
            Assert.Single(blameRange);
            Assert.Equal("Bob", blameRange[0].Author.Name);

            // Feature branch commit -> cherry-pick onto main -> revert on main
            await repo.CheckoutAsync("feature", new CheckoutOptions { CreateBranch = true });
            File.WriteAllText(Path.Combine(temp.Path, "feat.txt"), "feature content\n");
            await repo.StageAllAsync();
            var featCommit = await repo.CommitAsync("Feature commit", bob, bob);

            await repo.CheckoutAsync("main");
            var cpResult = await repo.CherryPickAsync(featCommit.Sha, alice);
            Assert.Equal(MergeStatus.Committed, cpResult.Status);
            Assert.NotEqual(cpResult.PreviousHeadId, cpResult.ResultingHeadId);
            Assert.True(File.Exists(Path.Combine(temp.Path, "feat.txt")));

            var revResult = await repo.RevertAsync("HEAD", alice);
            Assert.Equal(MergeStatus.Committed, revResult.Status);
            Assert.Equal(cpResult.ResultingHeadId, revResult.PreviousHeadId);
            Assert.False(File.Exists(Path.Combine(temp.Path, "feat.txt")));

            // Rebase a branch onto main
            await repo.CheckoutAsync("topic", new CheckoutOptions { CreateBranch = true, StartPoint = "HEAD~2" });
            File.WriteAllText(Path.Combine(temp.Path, "topic.txt"), "topic\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Topic commit", bob, bob);

            var rebaseResult = await repo.RebaseAsync("main");
            Assert.Equal(MergeStatus.Rebased, rebaseResult.Status);
            Assert.True(File.Exists(Path.Combine(temp.Path, "topic.txt")));

            // Clean dry-run and real clean
            var junkDir = Path.Combine(temp.Path, "junkdir");
            Directory.CreateDirectory(junkDir);
            File.WriteAllText(Path.Combine(junkDir, "tmp.txt"), "junk");
            File.WriteAllText(Path.Combine(temp.Path, "untracked.tmp"), "junk");

            var dryClean = await repo.Maintenance.CleanAsync(new CleanOptions { DryRun = true, IncludeDirectories = true });
            Assert.NotEmpty(dryClean);
            Assert.True(File.Exists(Path.Combine(temp.Path, "untracked.tmp")));

            var realClean = await repo.Maintenance.CleanAsync(new CleanOptions { IncludeDirectories = true });
            Assert.NotEmpty(realClean);
            Assert.False(File.Exists(Path.Combine(temp.Path, "untracked.tmp")));
            Assert.False(Directory.Exists(junkDir));

            // CommandTracer recorded commands
            Assert.NotEmpty(traces);
            Assert.All(traces, t => Assert.StartsWith("git ", t.Command));
        }

        [Fact]
        public async Task ArchiveExportWorktreesAndProgressReporting_WorkEndToEnd()
        {
            using var temp = new TempDirectory();
            var repoPath = Path.Combine(temp.Path, "main-repo");
            var wtPath = Path.Combine(temp.Path, "linked-wt");
            var zipPath = Path.Combine(temp.Path, "export", "release.zip");

            var repo = await TempDirectory.CreateInitializedRepoAsync(repoPath);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(repoPath, "app.txt"), "v1-app");
            File.WriteAllText(Path.Combine(repoPath, "other.txt"), "v1-other");
            await repo.StageAllAsync();
            await repo.CommitAsync("Initial", sig, sig);
            await repo.Tags.AddAsync("v1.0");

            // Export archive (filtered to app.txt with prefix)
            await repo.Objects.ExportArchiveAsync("v1.0", zipPath, new ArchiveOptions
            {
                Format = ArchiveFormat.Zip,
                Prefix = "pkg/",
                PathSpec = new[] { "app.txt" }
            });

            Assert.True(File.Exists(zipPath));
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var entry = zip.Entries.Single(e => e.FullName.Length > 0 && e.FullName[e.FullName.Length - 1] != '/');
                Assert.Equal("pkg/app.txt", entry.FullName);
                using var reader = new StreamReader(entry.Open());
                Assert.Equal("v1-app", reader.ReadToEnd());
            }

            // Linked worktree add -> list -> remove -> prune
            await repo.Worktrees.AddAsync(wtPath, "HEAD", new WorktreeAddOptions { NewBranchName = "wt-branch" });
            var worktrees = await repo.Worktrees.ListAsync();
            Assert.Equal(2, worktrees.Count);
            Assert.Contains(worktrees, w => w.BranchName == "wt-branch");

            await repo.Worktrees.RemoveAsync(wtPath);
            await repo.Worktrees.PruneAsync();
            Assert.Single(await repo.Worktrees.ListAsync());

            // Progress callback on Clone (--progress) via file:// URI (forces pack transfer)
            var clonePath = Path.Combine(temp.Path, "cloned-progress");
            var progressUpdates = new ConcurrentBag<GitProgress>();
            var progress = new SyncProgress<GitProgress>(p => progressUpdates.Add(p));
            await GitRepository.CloneAsync(new Uri(repoPath).AbsoluteUri, clonePath, new CloneOptions { Progress = progress });
            Assert.NotEmpty(progressUpdates);
        }

        [Fact]
        public async Task CopyFileToStreamAsync_And_CommitStreamAsync_WorkEndToEnd()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var binaryPayload = new byte[] { 0x00, 0xFF, 0x0A, 0x0D, 0x7F, 0x42, 0x00 };
            File.WriteAllBytes(Path.Combine(temp.Path, "blob.bin"), binaryPayload);
            await repo.StageAllAsync();
            await repo.CommitAsync("Commit 1\n\nBody line 1", sig, sig);

            File.WriteAllText(Path.Combine(temp.Path, "two.txt"), "two");
            await repo.StageAllAsync();
            await repo.CommitAsync("Commit 2\n\nBody line 2", sig, sig);

            File.WriteAllText(Path.Combine(temp.Path, "three.txt"), "three");
            await repo.StageAllAsync();
            await repo.CommitAsync("Commit 3", sig, sig);

            // CopyFileToStreamAsync streams raw binary directly into destination stream
            using (var ms = new MemoryStream())
            {
                var found = await repo.Objects.CopyFileToStreamAsync("HEAD", "blob.bin", ms);
                Assert.True(found);
                Assert.Equal(binaryPayload, ms.ToArray());
            }

            using (var msMissing = new MemoryStream())
            {
                var found = await repo.Objects.CopyFileToStreamAsync("HEAD", "does-not-exist.bin", msMissing);
                Assert.False(found);
                Assert.Equal(0, msMissing.Length);
            }

            // StreamAsync yields commits lazily with multiline messages preserved
            var streamed = new System.Collections.Generic.List<Commit>();
            await foreach (var c in repo.Commits.StreamAsync())
            {
                streamed.Add(c);
            }

            Assert.Equal(3, streamed.Count);
            Assert.Equal("Commit 3", streamed[0].MessageShort);
            Assert.Contains("Body line 2", streamed[1].Message);
            Assert.Contains("Body line 1", streamed[2].Message);

            // Early break terminates enumeration cleanly
            var firstOnly = new System.Collections.Generic.List<Commit>();
            await foreach (var c in repo.Commits.StreamAsync())
            {
                firstOnly.Add(c);
                break;
            }

            Assert.Single(firstOnly);
            Assert.Equal(streamed[0].Id, firstOnly[0].Id);
        }

        private sealed class SyncProgress<T> : IProgress<T>
        {
            private readonly Action<T> _callback;

            public SyncProgress(Action<T> callback)
            {
                _callback = callback;
            }

            public void Report(T value) => _callback(value);
        }
    }
}
