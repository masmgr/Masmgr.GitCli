using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class DiffIntegrationTests
    {
        [Fact]
        public async Task Compare_ConflictedPathContributesEachNumStatRecordOnce()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "shared");
            File.WriteAllText(file, "base\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("base");
            await repo.Branches.AddAsync("other");

            File.WriteAllText(file, "local\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("local");
            await repo.CheckoutAsync("other");
            File.WriteAllText(file, "remote\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("remote");
            await repo.CheckoutAsync("main");
            Assert.True((await repo.MergeAsync("other")).HasConflicts);

            var raw = await repo.ExecuteRawAsync(new[] { "diff", "--numstat", "-z", "--" });
            var stats = Masmgr.GitCli.Parsers.DiffParser.ParseNumStatZ(raw.StandardOutput);
            var patch = await repo.Diff.CompareAsync();
            Assert.Contains(patch.Files, entry => entry.Status == ChangeKind.Conflicted);
            Assert.Equal(stats.Select(entry => entry.LinesAdded), patch.Files.Select(entry => entry.LinesAdded));
            Assert.Equal(stats.Sum(entry => entry.LinesAdded), patch.TotalLinesAdded);
            Assert.Equal(stats.Sum(entry => entry.LinesDeleted), patch.TotalLinesDeleted);
        }

        [Fact]
        public async Task TagDiff_RenameDetectionCombinesDeletionAndAddition()
        {
            using var temp = new TempDirectory();
            var repo = await TaggedHistoryFixture.CreateAsync(temp.Path);

            var noRenameChanges = await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Disabled
            });
            Assert.Contains(noRenameChanges, e => e.Path == "original.txt" && e.Status == ChangeKind.Deleted);
            Assert.Contains(noRenameChanges, e => e.Path == "renamed.txt" && e.Status == ChangeKind.Added);

            var withRenameChanges = await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Renames
            });
            Assert.Contains(withRenameChanges, e => e.Path == "renamed.txt" && e.OldPath == "original.txt" && e.Status == ChangeKind.Renamed);
        }

        [Fact]
        public async Task TagDiff_AddedAndModifiedPathsFeedBatchRead()
        {
            using var temp = new TempDirectory();
            var repo = await TaggedHistoryFixture.CreateAsync(temp.Path);

            var amFileNames = await repo.Diff.CompareFileNamesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Disabled,
                DiffFilter = "AM"
            });
            Assert.Equal(3, amFileNames.Count);
            Assert.Contains("renamed.txt", amFileNames);
            Assert.Contains("image.bin", amFileNames);
            Assert.Contains("日本語.txt", amFileNames);

            var batchTargets = amFileNames.Concat(new[] { "does-not-exist.txt" }).ToList();
            var batchData = await repo.Objects.ReadFilesBatchAsync("v2.0", batchTargets);

            Assert.Equal(4, batchData.Count);
            Assert.NotNull(batchData["renamed.txt"]);
            Assert.Equal(TaggedHistoryFixture.SecondImage, batchData["image.bin"]);
            Assert.Equal(TaggedHistoryFixture.JapaneseText, Encoding.UTF8.GetString(batchData["日本語.txt"]!));
            Assert.Null(batchData["does-not-exist.txt"]);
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
