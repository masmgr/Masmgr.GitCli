using System;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class DiffCommandTests
    {
        [Fact]
        public async Task DiffOptions_BuildsRenameDetectionDiffFilterAndMergeBaseFlags()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Diff.CompareFileNamesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Disabled,
                DiffFilter = "AM",
                UseMergeBase = true
            });

            var args1 = Assert.Single(recorder.Requests).Arguments;
            Assert.Contains("--no-renames", args1);
            Assert.Contains("--diff-filter=AM", args1);
            Assert.Contains("v1.0...v2.0", args1);

            recorder.Requests.Clear();
            await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Renames,
                RenameSimilarityThreshold = 75
            });
            Assert.Contains("-M75%", Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Copies,
                RenameSimilarityThreshold = 60
            });
            Assert.Contains("-C60%", Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions { RenameDetection = RenameDetectionMode.Renames });
            Assert.Contains("-M", Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions { RenameDetection = RenameDetectionMode.Copies });
            Assert.Contains("-C", Assert.Single(recorder.Requests).Arguments);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions { RenameSimilarityThreshold = 0 }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions { RenameSimilarityThreshold = 101 }));
        }

        [Fact]
        public async Task CompareRaw_RequestsUnabbreviatedZeroTerminatedOutput()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Diff.CompareRawAsync("a", "b", new DiffOptions { RenameDetection = RenameDetectionMode.Disabled, ContextLines = 2 });
            Assert.Equal(new[] { "diff", "--raw", "--no-abbrev", "-z", "--no-renames", "a", "b", "--" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public void CompareFileNames_AcceptsTypedFiltersAndRejectsAmbiguousInput()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            var id = new ObjectId(new string('a', 40));
            var options = new DiffOptions { ChangeKinds = DiffFilter.Added | DiffFilter.Modified };
            repo.Diff.CompareFileNames(id, id, options);
            Assert.Contains("--diff-filter=AM", Assert.Single(recorder.Requests).Arguments);
            options.DiffFilter = "D";
            Assert.Throws<ArgumentException>(() => repo.Diff.CompareFileNames(id, id, options));
            options.DiffFilter = null;
            options.ChangeKinds = (DiffFilter)512;
            Assert.Throws<ArgumentOutOfRangeException>(() => repo.Diff.CompareFileNames(null, null, options));
        }
    }
}
