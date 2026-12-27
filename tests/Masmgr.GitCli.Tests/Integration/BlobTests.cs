using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class BlobTests
    {
        [Theory]
        [InlineData("unknown-revision", "dir/file")]
        [InlineData("HEAD", "missing")]
        public async Task MissingFileOrRevision_IsAbsentAcrossReadModes(string revision, string path)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var objects = repo.Objects;
            Assert.Null(await objects.ReadFileBytesAsync(revision, path));
            Assert.Null(await objects.ReadFileTextAsync(revision, path));
            Assert.Null((await objects.ReadFilesBatchAsync(revision, new[] { path }))[path]);
            using var destination = new MemoryStream();
            Assert.False(await objects.CopyFileToStreamAsync(revision, path, destination));
            Assert.Equal(0, destination.Length);
        }

        [Fact]
        public async Task DirectoryRead_RejectsNonBlobsAcrossReadModes()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var directory = Directory.CreateDirectory(Path.Combine(temp.Path, "dir"));
            File.WriteAllText(Path.Combine(directory.FullName, "file"), "contents");
            await repo.StageAllAsync();
            await repo.CommitAsync("base");
            var objects = repo.Objects;
            await Assert.ThrowsAsync<InvalidDataException>(() => objects.ReadFileBytesAsync("HEAD", "dir"));
            await Assert.ThrowsAsync<InvalidDataException>(() => objects.ReadFileTextAsync("HEAD", "dir"));
            await Assert.ThrowsAsync<InvalidDataException>(() => objects.ReadFilesBatchAsync("HEAD", new[] { "dir" }));
            await Assert.ThrowsAsync<InvalidDataException>(() => objects.CopyFileToStreamAsync("HEAD", "dir", Stream.Null));
        }

        [Fact]
        public async Task OversizedBlob_FailedBufferedReadsReleaseTheSingleReadSlotForStreaming()
        {
            using var temp = new TempDirectory();
            var (raw, _, id) = await CreateBlobLimitFixtureAsync(temp.Path);
            var limited = new GitRepository(temp.Path, new GitRepositoryOptions
            {
                MaxBlobSizeBytes = raw.Length - 1,
                MaxConcurrentReads = 1,
                DefaultTimeout = TimeSpan.FromSeconds(15)
            }).Objects;
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var ct = stop.Token;

            await Assert.ThrowsAsync<InvalidDataException>(() => limited.ReadFileBytesAsync("HEAD", "large", ct));
            await Assert.ThrowsAsync<InvalidDataException>(() => limited.ReadFileTextAsync("HEAD", "large", cancellationToken: ct));
            await Assert.ThrowsAsync<InvalidDataException>(() => limited.ReadBlobsBatchAsync(new[] { id }, ct));
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                await foreach (var _ in limited.StreamBlobsAsync(new[] { id }, ct)) { }
            });

            Assert.True(await limited.CopyFileToStreamAsync("HEAD", "large", Stream.Null, ct));
            await limited.ProcessBlobsAsync(new[] { id }, (_, stream, token) =>
                stream!.CopyToAsync(Stream.Null, 8192, token), ct);
        }

        [Fact]
        public async Task DirectReads_AcceptExactByteLimitBeforeDecodingUnicode()
        {
            using var temp = new TempDirectory();
            var (raw, text, _) = await CreateBlobLimitFixtureAsync(temp.Path);
            var exact = OpenAtByteLimit(temp.Path, raw.Length).Objects;
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));

            Assert.Equal(raw, await exact.ReadFileBytesAsync("HEAD", "large", stop.Token));
            Assert.Equal(text, await exact.ReadFileTextAsync("HEAD", "large", cancellationToken: stop.Token));
        }

        [Fact]
        public async Task BatchReads_DuplicatesEmptyAndMissingFilesFitWithinExactBudget()
        {
            using var temp = new TempDirectory();
            var (raw, _, id) = await CreateBlobLimitFixtureAsync(temp.Path);
            var exact = OpenAtByteLimit(temp.Path, raw.Length).Objects;
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));

            Assert.Equal(raw, (await exact.ReadBlobsBatchAsync(new[] { id, id }, stop.Token))[id]);
            var files = await exact.ReadFilesBatchAsync("HEAD", new[] { "large", "empty", "large", "missing" }, stop.Token);
            Assert.Null(files["missing"]);
            Assert.Empty(files["empty"]!);
            Assert.Equal(raw, files["large"]);
        }

        [Fact]
        public async Task BatchReads_RejectCombinedSizeOneByteOverBudget()
        {
            using var temp = new TempDirectory();
            var (raw, _, id) = await CreateBlobLimitFixtureAsync(temp.Path);
            var repo = OpenAtByteLimit(temp.Path, raw.Length);
            var small = new ObjectId((await repo.ExecuteRawAsync(new[] { "rev-parse", "HEAD:one" })).StandardOutput);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));

            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadBlobsBatchAsync(new[] { id, small }, stop.Token));
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "large", "one" }, stop.Token));
        }

        private static GitRepository OpenAtByteLimit(string path, int bytes) =>
            new GitRepository(path, new GitRepositoryOptions { MaxBlobSizeBytes = bytes, MaxBatchSizeBytes = bytes });

        private static async Task<(byte[] Raw, string Text, ObjectId Id)> CreateBlobLimitFixtureAsync(string path)
        {
            var source = await TempDirectory.CreateInitializedRepoAsync(path);
            var text = new string('x', 256 * 1024) + "日本語";
            File.WriteAllText(Path.Combine(path, "large"), text, Encoding.Unicode);
            File.WriteAllBytes(Path.Combine(path, "empty"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(path, "one"), new byte[] { 1 });
            await source.StageAllAsync();
            await source.CommitAsync("fixture", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            var raw = File.ReadAllBytes(Path.Combine(path, "large"));
            var id = new ObjectId((await source.ExecuteRawAsync(new[] { "rev-parse", "HEAD:large" })).StandardOutput);
            return (raw, text, id);
        }

        [Fact]
        public async Task ZeroLimits_AllowEmptyFilesAndRejectNegativeOptions()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllBytes(Path.Combine(temp.Path, "empty"), Array.Empty<byte>());
            await repo.StageAllAsync();
            await repo.CommitAsync("empty", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            var options = new GitRepositoryOptions { MaxBlobSizeBytes = 0, MaxBatchSizeBytes = 0 };
            var limited = new GitRepository(temp.Path, options);
            Assert.Equal(string.Empty, limited.Objects.ReadFileText("HEAD", "empty"));
            Assert.Empty(limited.Objects.ReadFilesBatch("HEAD", new[] { "empty" })["empty"]!);
            Assert.Throws<ArgumentOutOfRangeException>(() => new GitRepository(temp.Path,
                new GitRepositoryOptions { MaxBlobSizeBytes = -1 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new GitRepository(temp.Path,
                new GitRepositoryOptions { MaxBatchSizeBytes = -1 }));
        }

        [Theory]
        [InlineData(300, 2)]
        [InlineData(2000, 4)]
        public async Task LargePathBatch_PreservesAliasesAndIndependentBuffersUnderOneReadSlot(int count, int expectedCommands)
        {
            using var temp = new TempDirectory();
            var source = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await BatchFixture.ImportAsync(temp.Path, count, 2);
            var paths = (await source.Objects.ListTreeAsync("HEAD")).ToList();
            paths.Add("/" + paths[0]);
            int commands = 0;
            var repo = new GitRepository(temp.Path, new GitRepositoryOptions
            {
                MaxConcurrentReads = 1,
                CommandTracer = _ => commands++
            });
            commands = 0;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var results = await repo.Objects.ReadFilesBatchAsync("HEAD", paths, deadline.Token);
            Assert.Equal(expectedCommands, commands);
            Assert.Equal(paths.Count, results.Count);
            foreach (var path in paths)
            {
                Assert.Equal(path.TrimStart('/').Substring(3), System.Text.Encoding.ASCII.GetString(results[path]!));
            }
            Assert.NotSame(results[paths[0]], results["/" + paths[0]]);

            var limited = new GitRepository(temp.Path, new GitRepositoryOptions { MaxBatchSizeBytes = count * 8L });
            await Assert.ThrowsAsync<InvalidDataException>(() => limited.Objects.ReadFilesBatchAsync("HEAD", paths, deadline.Token));

            paths.Add("missing");
            var mixed = await repo.Objects.ReadFilesBatchAsync("HEAD", paths, deadline.Token);
            Assert.Null(mixed["missing"]);
            Assert.Equal(results[paths[0]], mixed[paths[0]]);
        }

        [Fact]
        public async Task BatchOutsideRepository_PreservesGitError()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            Directory.Move(Path.Combine(temp.Path, ".git"), Path.Combine(temp.Path, "saved.git"));
            var ids = new[] { new ObjectId(new string('a', 40)) };
            await Assert.ThrowsAsync<Exceptions.RepositoryNotFoundException>(() => repo.Objects.ReadBlobsBatchAsync(ids));
        }

        [Fact]
        public async Task RawDiff_AddedObjectsCanBeReadInADeduplicatedBatch()
        {
            using var temp = new TempDirectory();
            var (repo, data) = await CreateBinaryHistoryAsync(temp.Path);
            var changes = repo.Diff.CompareRaw("HEAD~", "HEAD");
            var added = Assert.Single(changes, change => change.Path == "a.bin");
            Assert.Null(added.OldObjectId);
            var first = Assert.IsType<ObjectId>(added.NewObjectId);
            var last = Assert.IsType<ObjectId>(Assert.Single(changes, change => change.Path == "b.bin").NewObjectId);
            var missing = new ObjectId(new string('0', first.Sha.Length));
            var ids = new[] { first, first, missing, last };

            var batch = repo.Objects.ReadBlobsBatch(ids);
            Assert.Equal(3, batch.Count);
            Assert.Equal(data, batch[first]);
            Assert.Null(batch[missing]);
            Assert.Empty(batch[last]!);
        }

        [Fact]
        public async Task ReadFilesBatch_DistinguishesBinaryEmptyAndMissingFiles()
        {
            using var temp = new TempDirectory();
            var (repo, data) = await CreateBinaryHistoryAsync(temp.Path);

            var paths = await repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "a.bin", "b.bin", "missing" });
            Assert.Equal(data, paths["a.bin"]);
            Assert.Empty(paths["b.bin"]!);
            Assert.Null(paths["missing"]);
        }

        private static async Task<(GitRepository Repo, byte[] Data)> CreateBinaryHistoryAsync(string path)
        {
            var repo = await TempDirectory.CreateInitializedRepoAsync(path);
            var sig = TempDirectory.DefaultSignature;
            await repo.CommitAsync("base", sig, sig, new CommitOptions { AllowEmptyCommit = true });
            var data = new byte[150000];
            new Random(123).NextBytes(data);
            data[0] = 0;
            File.WriteAllBytes(Path.Combine(path, "a.bin"), data);
            File.WriteAllBytes(Path.Combine(path, "b.bin"), Array.Empty<byte>());
            await repo.StageAllAsync();
            await repo.CommitAsync("add binary files", sig, sig);
            return (repo, data);
        }
    }
}
