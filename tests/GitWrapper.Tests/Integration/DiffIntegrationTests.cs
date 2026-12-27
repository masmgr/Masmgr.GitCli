using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class DiffIntegrationTests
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

            // Tree listing (full, subPath filter, and non-existent subPath)
            var treeFiles = await repo.Objects.ListTreeAsync("v2.0");
            Assert.Contains("keep.txt", treeFiles);
            Assert.Contains("日本語.txt", treeFiles);
            Assert.DoesNotContain("original.txt", treeFiles);

            // Missing file text read & custom encoding (UTF-16)
            Assert.Null(await repo.Objects.ReadFileTextAsync("v1.0", "日本語.txt"));

            var subDir = Path.Combine(temp.Path, "sub");
            Directory.CreateDirectory(subDir);
            File.WriteAllText(Path.Combine(subDir, "utf16.txt"), "UTF16日本語", Encoding.Unicode);
            await repo.StageAllAsync();
            await repo.CommitAsync("Add utf16 in sub", sig, sig);

            var subTree = await repo.Objects.ListTreeAsync("HEAD", "sub");
            Assert.Equal(new[] { "sub/utf16.txt" }, subTree);
            Assert.Empty(await repo.Objects.ListTreeAsync("HEAD", "no-such-dir"));

            var utf16Text = await repo.Objects.ReadFileTextAsync("HEAD", "sub/utf16.txt", Encoding.Unicode);
            Assert.Equal("UTF16日本語", utf16Text);
        }

        [Fact]
        public async Task Diff_UseMergeBase_ThreeDotDiffVsTwoDotDiff()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(temp.Path, "base.txt"), "base\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Base", sig, sig);

            await repo.Branches.AddAsync("feature");

            // Commit on main only
            File.WriteAllText(Path.Combine(temp.Path, "main-only.txt"), "main\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Main commit", sig, sig);

            // Commit on feature only
            await repo.CheckoutAsync("feature");
            File.WriteAllText(Path.Combine(temp.Path, "feature-only.txt"), "feature\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Feature commit", sig, sig);

            // 2-dot diff (main..feature): includes both main-only.txt and feature-only.txt
            var twoDot = await repo.Diff.CompareFileNamesAsync("main", "feature", new DiffOptions { UseMergeBase = false });
            Assert.Contains("main-only.txt", twoDot);
            Assert.Contains("feature-only.txt", twoDot);

            // 3-dot diff (main...feature): changes introduced on feature since merge-base only
            var threeDot = await repo.Diff.CompareFileNamesAsync("main", "feature", new DiffOptions { UseMergeBase = true });
            Assert.Equal(new[] { "feature-only.txt" }, threeDot);
        }

        [Fact]
        public async Task StagedAndCommitDiff_ReportBinaryChangesAndApplyPathSpec()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var f1 = Path.Combine(temp.Path, "one.txt");
            var bin = Path.Combine(temp.Path, "data.bin");
            File.WriteAllText(f1, "a\nb\n");
            await repo.StageAllAsync();
            var c1 = await repo.CommitAsync("C1", sig, sig);

            // Staged diff (--cached) including binary file
            File.WriteAllText(f1, "a\nb\nc\n");
            File.WriteAllBytes(bin, new byte[] { 0x00, 0x01, 0x02, 0xFF, 0x00 });
            await repo.StageAllAsync();

            var stagedDiff = await repo.Diff.CompareAsync(options: new DiffOptions { Staged = true });
            Assert.Equal(2, stagedDiff.Files.Count);
            Assert.Contains(stagedDiff.Files, d => d.Path == "data.bin" && d.IsBinary);
            Assert.Equal(1, stagedDiff.Files.Single(d => d.Path == "one.txt").LinesAdded);

            var c2 = await repo.CommitAsync("C2", sig, sig);

            // Commit-to-commit diff with PathSpec
            var rangeDiff = await repo.Diff.CompareAsync(c1.Sha, c2.Sha, new DiffOptions { PathSpec = new[] { "one.txt" } });
            Assert.Single(rangeDiff.Files);
            Assert.Equal("one.txt", rangeDiff.Files[0].Path);
        }

        [Fact]
        public async Task WorkingTreeDiff_ReportsLineCountsAndPatch()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var filePath = Path.Combine(temp.Path, "code.cs");
            File.WriteAllText(filePath, "line1\nline2\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("C1", sig, sig);

            // Diff working tree
            File.WriteAllText(filePath, "line1\nline2-edited\nline3\n");
            var stats = await repo.Diff.CompareAsync();
            Assert.Single(stats.Files);
            Assert.Equal(2, stats.TotalLinesAdded);
            Assert.Equal(1, stats.TotalLinesDeleted);

            var patch = await repo.Diff.ComparePatchAsync();
            Assert.Contains("+line3", patch);
        }
    }
}
