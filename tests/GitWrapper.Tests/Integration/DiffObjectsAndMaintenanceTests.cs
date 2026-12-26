using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class DiffObjectsAndMaintenanceTests
    {
        [Fact]
        public async Task TagDiff_RenameOffOn_FileList_AndBatchObjectReads()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var binaryDataV1 = new byte[] { 0x00, 0x01, 0x0A, 0x0D, 0xFF, 0x00, 0x42 };
            var binaryDataV2 = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 };

            File.WriteAllText(Path.Combine(temp.Path, "keep.txt"), "unchanged\n");
            File.WriteAllText(Path.Combine(temp.Path, "original.txt"), "line1\nline2\nline3\nline4\nline5\n");
            File.WriteAllBytes(Path.Combine(temp.Path, "image.bin"), binaryDataV1);
            await repo.StageAllAsync();
            var c1 = await repo.CommitAsync("v1 commit", sig, sig);
            await repo.Tags.AddAsync("v1.0");

            // Rename original.txt -> renamed.txt, update binary, add Japanese text file
            await repo.Index.MoveAsync("original.txt", "renamed.txt");
            File.WriteAllBytes(Path.Combine(temp.Path, "image.bin"), binaryDataV2);
            File.WriteAllText(Path.Combine(temp.Path, "日本語.txt"), "タグ間の日本語コンテンツ\n2行目", new UTF8Encoding(false));
            await repo.StageAllAsync();
            var c2 = await repo.CommitAsync("v2 commit", sig, sig);
            await repo.Tags.AddAnnotatedAsync("v2.0", "Release 2.0", sig);

            // Tag single lookup and Commit ID resolution (peeling annotated tag)
            var v2Tag = await repo.Tags.GetAsync("v2.0");
            Assert.NotNull(v2Tag);
            Assert.True(v2Tag!.IsAnnotated);
            Assert.Equal(c2.Id, v2Tag.TargetId);
            Assert.Null(await repo.Tags.GetAsync("nonexistent-tag"));

            Assert.Equal(c1.Id, await repo.Commits.ResolveIdAsync("v1.0"));
            Assert.Equal(c2.Id, await repo.Commits.ResolveIdAsync("v2.0"));
            Assert.Null(await repo.Commits.ResolveIdAsync("no-such-rev"));

            // Diff with rename detection DISABLED (--no-renames): rename appears as Deleted + Added
            var noRenameChanges = await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Disabled
            });
            Assert.Contains(noRenameChanges, e => e.Path == "original.txt" && e.Status == ChangeKind.Deleted);
            Assert.Contains(noRenameChanges, e => e.Path == "renamed.txt" && e.Status == ChangeKind.Added);

            // Diff with rename detection ENABLED (-M): rename appears as Renamed
            var withRenameChanges = await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Renames
            });
            Assert.Contains(withRenameChanges, e => e.Path == "renamed.txt" && e.OldPath == "original.txt" && e.Status == ChangeKind.Renamed);

            // Lightweight file names only + DiffFilter=AM (only added/modified at v2.0)
            var amFileNames = await repo.Diff.CompareFileNamesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Disabled,
                DiffFilter = "AM"
            });
            Assert.Equal(3, amFileNames.Count);
            Assert.Contains("renamed.txt", amFileNames);
            Assert.Contains("image.bin", amFileNames);
            Assert.Contains("日本語.txt", amFileNames);

            // Single file reads (text & binary & missing)
            var jpText = await repo.Objects.ReadFileTextAsync("v2.0", "日本語.txt");
            Assert.Equal("タグ間の日本語コンテンツ\n2行目", jpText);
            Assert.Equal(binaryDataV1, await repo.Objects.ReadFileBytesAsync("v1.0", "image.bin"));
            Assert.Equal(binaryDataV2, await repo.Objects.ReadFileBytesAsync("v2.0", "image.bin"));
            Assert.Null(await repo.Objects.ReadFileBytesAsync("v1.0", "日本語.txt"));

            // Single-process batch read of all changed files + a missing file
            var batchTargets = amFileNames.Concat(new[] { "does-not-exist.txt" }).ToList();
            var batchData = await repo.Objects.ReadFilesBatchAsync("v2.0", batchTargets);

            Assert.Equal(4, batchData.Count);
            Assert.Equal(binaryDataV2, batchData["image.bin"]);
            Assert.Equal("タグ間の日本語コンテンツ\n2行目", Encoding.UTF8.GetString(batchData["日本語.txt"]!));
            Assert.Null(batchData["does-not-exist.txt"]);

            // Tree listing
            var treeFiles = await repo.Objects.ListTreeAsync("v2.0");
            Assert.Contains("keep.txt", treeFiles);
            Assert.Contains("日本語.txt", treeFiles);
            Assert.DoesNotContain("original.txt", treeFiles);
        }

        [Fact]
        public async Task Maintenance_CountObjectsGcRepackPruneFsckAndCommitGraph()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "hello\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("C1", sig, sig);

            var beforeGc = await repo.Maintenance.CountObjectsAsync();
            Assert.True(beforeGc.LooseObjectCount > 0);

            // Run GC to pack loose objects
            await repo.Maintenance.GcAsync(new GcOptions { PruneExpire = "now" });
            var afterGc = await repo.Maintenance.CountObjectsAsync();
            Assert.True(afterGc.PackCount >= 1);
            Assert.True(afterGc.PackedObjectCount > 0);

            // Repack, Prune (dry-run), Fsck, WriteCommitGraph
            await repo.Maintenance.RepackAsync(new RepackOptions { All = true, DeleteRedundantPacks = true });
            await repo.Maintenance.PruneAsync(new PruneOptions { DryRun = true });

            var fsck = await repo.Maintenance.FsckAsync(new FsckOptions { Full = true });
            Assert.True(fsck.IsHealthy);

            await repo.Maintenance.WriteCommitGraphAsync();
            Assert.True(File.Exists(Path.Combine(temp.Path, ".git", "objects", "info", "commit-graph")));
        }
    }
}
