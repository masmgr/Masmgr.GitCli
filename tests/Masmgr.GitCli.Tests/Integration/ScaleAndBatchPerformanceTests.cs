using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Options;
using Xunit;
using Xunit.Abstractions;

namespace Masmgr.GitCli.Tests.Integration
{
    [Trait("Category", "Scale")]
    public class ScaleAndBatchPerformanceTests
    {
        private readonly ITestOutputHelper _output;

        public ScaleAndBatchPerformanceTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Theory]
        [InlineData(1)]
        [InlineData(12)]
        public async Task UntrackedFiles_MeasureSpellingChecksAtDifferentDepths(int depth)
        {
            using var temp = new TempDirectory();
            var commands = 0;
            var repo = await GitRepository.InitAsync(temp.Path, repositoryOptions:
                new GitRepositoryOptions { CommandTracer = _ => commands++ });
            var directory = string.Join("/", Enumerable.Repeat("dir", depth));
            Directory.CreateDirectory(Path.Combine(temp.Path, directory));
            var paths = Enumerable.Range(0, 128).Select(i => $"{directory}/file{i:D3}.txt").ToArray();
            foreach (var path in paths)
            {
                File.WriteAllText(Path.Combine(temp.Path, path), "new");
            }

            // Isolate the filesystem cost from Git startup. Timing is diagnostic only.
            var timer = Stopwatch.StartNew();
            var matches = paths.Count(path => RepositoryPaths.HasExactSpelling(temp.Path, path));
            timer.Stop();
            _output.WriteLine($"Exact spelling for {matches} untracked files at depth {depth} took {timer.Elapsed}.");
            Assert.Equal(paths.Length, matches);

            commands = 0;
            Assert.Equal(Models.FileStatus.NewInWorkdir, await repo.GetFileStatusAsync(paths[0]));
            Assert.Equal(1, commands);
        }

        [Fact]
        public async Task ThousandsOfRenames_UseTwoCommandsAndPreserveEveryPayload()
        {
            using var temp = new TempDirectory();
            int commands = 0;
            var repo = await GitRepository.InitAsync(temp.Path, new InitOptions { InitialBranchName = "main" },
                new GitRepositoryOptions { CommandTracer = _ => commands++ });
            await BatchFixture.ImportAsync(temp.Path, 2000, 2);
            commands = 0;
            var changes = await repo.Diff.CompareRawAsync("HEAD~", "HEAD", new DiffOptions { RenameDetection = RenameDetectionMode.Renames });
            Assert.Equal(2000, changes.Count);
            var results = await repo.Objects.ReadBlobsBatchAsync(changes.Select(c => c.NewObjectId!));
            Assert.Equal(2, commands);
            foreach (var change in changes)
            {
                Assert.Equal(Models.ChangeKind.Renamed, change.Status);
                Assert.Equal(change.OldObjectId, change.NewObjectId);
                Assert.Equal(change.Path.Substring(3), Encoding.ASCII.GetString(results[change.NewObjectId!]!));
            }
        }

        [Fact]
        public async Task LargeDiff_300Files_NoRenamesAndBatchRead_MatchesAllFileContents()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.Config.SetAsync("core.autocrlf", "false");
            var sig = TempDirectory.DefaultSignature;

            var utf8 = new UTF8Encoding(false);
            var expectedV2 = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            // Create 300 files across nested directories (including Japanese filenames and binary files)
            for (var i = 0; i < 300; i++)
            {
                var relPath = i % 10 == 0
                    ? $"日本語ディレクトリ/ファイル_{i:D3}.txt"
                    : i % 15 == 0
                        ? $"bin/data_{i:D3}.bin"
                        : $"src/mod_{i / 50}/file_{i:D3}.txt";

                var fullPath = Path.Combine(temp.Path, relPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

                byte[] bytes = i % 15 == 0
                    ? new byte[] { 0x00, (byte)(i & 0xFF), 0x0A, 0xFF, 0x00, 0x42 }
                    : utf8.GetBytes($"v1 content for file {i}\nline 2\n");

                File.WriteAllBytes(fullPath, bytes);
                expectedV2[relPath] = bytes;
            }

            await repo.StageAllAsync();
            await repo.CommitAsync("v1: 300 files", sig, sig);
            await repo.Tags.AddAsync("v1.0");

            // Modify 100 files, delete 50 files, add 50 new files
            var allV1Paths = expectedV2.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

            for (var i = 0; i < 100; i++)
            {
                var rel = allV1Paths[i];
                var updated = rel.EndsWith(".bin", StringComparison.Ordinal)
                    ? new byte[] { 0x89, 0x50, (byte)(i & 0xFF), 0x00, 0x0A }
                    : utf8.GetBytes($"v2 modified content for {rel}\nadded line\n");
                File.WriteAllBytes(Path.Combine(temp.Path, rel), updated);
                expectedV2[rel] = updated;
            }

            for (var i = 100; i < 150; i++)
            {
                var rel = allV1Paths[i];
                File.Delete(Path.Combine(temp.Path, rel));
                expectedV2.Remove(rel);
            }

            for (var i = 0; i < 50; i++)
            {
                var rel = $"added/new_{i:D3}.txt";
                var full = Path.Combine(temp.Path, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                var bytes = utf8.GetBytes($"brand new file {i}\n");
                File.WriteAllBytes(full, bytes);
                expectedV2[rel] = bytes;
            }

            await repo.StageAllAsync();
            await repo.CommitAsync("v2: 100 modified, 50 deleted, 50 added", sig, sig);
            await repo.Tags.AddAsync("v2.0");

            // Lightweight diff with --no-renames and DiffFilter=AM should yield 150 paths (100 modified + 50 added)
            var swDiff = Stopwatch.StartNew();
            var amPaths = await repo.Diff.CompareFileNamesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Disabled,
                DiffFilter = "AM"
            });
            swDiff.Stop();

            Assert.Equal(150, amPaths.Count);

            int commands = 0;
            var reader = new GitRepository(temp.Path, new GitRepositoryOptions { CommandTracer = _ => commands++ });
            commands = 0;
            var swBatchAll = Stopwatch.StartNew();
            var batchContents = await reader.Objects.ReadFilesBatchAsync("v2.0", amPaths);
            swBatchAll.Stop();

            Assert.Equal(1, commands);
            Assert.Equal(150, batchContents.Count);
            foreach (var path in amPaths)
            {
                Assert.True(batchContents.TryGetValue(path, out var actual));
                Assert.Equal(expectedV2[path], actual);
            }

            // Wall-clock comparisons run separately in the benchmark harness.
            _output.WriteLine($"Diff 300 files (--no-renames): {swDiff.ElapsedMilliseconds} ms");
            _output.WriteLine($"Batch read 150 files (1 process): {swBatchAll.ElapsedMilliseconds} ms");
        }
    }
}
