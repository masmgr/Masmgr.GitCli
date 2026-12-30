using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class DiffCommandTests
    {
        private sealed class CountingPathSpecs(params string[] paths) : IReadOnlyList<string>
        {
            public int Enumerations { get; private set; }
            public int Count => paths.Length;
            public string this[int index] => paths[index];

            public IEnumerator<string> GetEnumerator()
            {
                Enumerations++;
                return ((IEnumerable<string>)paths).GetEnumerator();
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        [Fact]
        public async Task Compare_CapturesOptionsAndPathSpecsOnceForBothStatisticsCommands()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var source = new[] { "src/*.cs", "-notes" };
            var paths = new CountingPathSpecs(source);
            var options = new DiffOptions
            {
                ContextLines = 3,
                IgnoreWhitespace = true,
                RenameDetection = RenameDetectionMode.Renames,
                RenameSimilarityThreshold = 75,
                ChangeKinds = DiffFilter.Added | DiffFilter.Modified,
                UseMergeBase = true,
                PathSpec = paths
            };

            // Changes after the first command starts must not affect the second.
            recorder.Respond = _ =>
            {
                options.Staged = true;
                options.IgnoreWhitespace = false;
                source[0] = "other";
                recorder.Respond = null;
                return null;
            };

            await repo.Diff.CompareAsync("base", "topic", options);

            Assert.Equal(1, paths.Enumerations);
            Assert.Collection(recorder.Requests,
                r => Assert.Equal(Expected("--name-status"), r.Arguments),
                r => Assert.Equal(Expected("--numstat"), r.Arguments));

            static string[] Expected(string format) =>
                new[] { "diff", format, "-z", "-w", "-M75%", "--diff-filter=AM", "base...topic", "--", "src/*.cs", "-notes" };
        }

        [Fact]
        public async Task StagedDiff_OnlyIncludesContextLinesInPatches()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var options = new DiffOptions { Staged = true, ContextLines = 2, IgnoreWhitespace = true };

            await repo.Diff.ComparePatchAsync("HEAD", options: options);
            await repo.Diff.CompareFileNamesAsync("HEAD", options: options);

            Assert.Collection(recorder.Requests,
                r => Assert.Equal(new[] { "diff", "--patch", "--no-ext-diff", "--no-textconv", "--src-prefix=a/", "--dst-prefix=b/", "--cached", "-U2", "-w", "HEAD", "--" }, r.Arguments),
                r => Assert.Equal(new[] { "diff", "--name-only", "-z", "--cached", "-w", "HEAD", "--" }, r.Arguments));
        }

        [Fact]
        public async Task CompareFileNames_DisablesRenamesAndAppliesFilterToMergeBaseRange()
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

            var args = Assert.Single(recorder.Requests).Arguments;
            Assert.Contains("--no-renames", args);
            Assert.Contains("--diff-filter=AM", args);
            Assert.Contains("v1.0...v2.0", args);
        }

        [Theory]
        [InlineData(RenameDetectionMode.Renames, 1, "-M1%")]
        [InlineData(RenameDetectionMode.Renames, 75, "-M75%")]
        [InlineData(RenameDetectionMode.Copies, 60, "-C60%")]
        [InlineData(RenameDetectionMode.Copies, 100, "-C100%")]
        [InlineData(RenameDetectionMode.Renames, null, "-M")]
        [InlineData(RenameDetectionMode.Copies, null, "-C")]
        public async Task CompareFileChanges_BuildsSimilarityFlag(RenameDetectionMode mode, int? threshold, string expected)
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = mode,
                RenameSimilarityThreshold = threshold
            });

            Assert.Contains(expected, Assert.Single(recorder.Requests).Arguments);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(101)]
        public async Task CompareFileChanges_RejectsInvalidSimilarityBeforeExecution(int threshold)
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions { RenameSimilarityThreshold = threshold }));
            Assert.Empty(recorder.Requests);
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
