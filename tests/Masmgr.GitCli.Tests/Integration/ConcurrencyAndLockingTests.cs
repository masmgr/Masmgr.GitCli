using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Options;
using Xunit;
using Xunit.Abstractions;

namespace Masmgr.GitCli.Tests.Integration
{
    [Collection(nameof(ConcurrencyAndLockingTests))]
    [Trait("Category", "Concurrency")]
    public class ConcurrencyAndLockingTests(ITestOutputHelper output)
    {
        private readonly ConcurrencyTestTrace _trace = new(output);

        [Fact]
        public async Task Archive_WaitsForReadersBeforeCreatingTheOutputDirectory()
        {
            using var temp = new TempDirectory();
            var repo = await _trace.InitializeAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var writer = await _trace.OpenAsync(temp.Path);
            var directory = Path.Combine(temp.Path, "dist");
            var output = Path.Combine(directory, "source.zip");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await using (var log = repo.Commits.StreamAsync(cancellationToken: deadline.Token).GetAsyncEnumerator())
            {
                Assert.True(await log.MoveNextAsync());
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                var queued = writer.Objects.ExportArchiveAsync("HEAD", output, cancellationToken: stop.Token);
                Assert.False(Directory.Exists(directory));
                stop.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
                Assert.False(Directory.Exists(directory));
            }

            await writer.Objects.ExportArchiveAsync("HEAD", output, cancellationToken: deadline.Token);
            Assert.True(File.Exists(output));
        }

        [Fact]
        public async Task RepositoryQueries_ShareReadSlotsWithActiveHistoryStream()
        {
            using var temp = new TempDirectory();
            var source = await _trace.InitializeAsync(temp.Path);
            var commit = await source.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var options = new GitRepositoryOptions { MaxConcurrentReads = 2 };
            var reader = await _trace.OpenAsync(temp.Path, options);
            var other = await _trace.OpenAsync(temp.Path, options);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = deadline.Token;
            await using var log = reader.Commits.StreamAsync(cancellationToken: token).GetAsyncEnumerator();
            Assert.True(await log.MoveNextAsync());

            Assert.Equal("main", await other.GetCurrentBranchNameAsync(token));
            Assert.Equal(commit.Id, (await other.GetHeadAsync(token))!.TipId);
            Assert.Equal("Test User", (await other.GetSnapshotAsync(cancellationToken: token)).DefaultSignature!.Name);
            Assert.Equal("Test User", await other.Config.GetAsync("user.name", cancellationToken: token));
        }

        [Fact]
        public async Task SharedReaderLimit_CoversBlobStreamsAndCancelledWaits()
        {
            using var temp = new TempDirectory();
            var source = await _trace.InitializeAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            await source.CommitAsync("base", sig, sig, new CommitOptions { AllowEmptyCommit = true });
            File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "value");
            await source.StageAllAsync();
            await source.CommitAsync("next", sig, sig);
            var blob = Assert.Single(await source.Diff.CompareRawAsync("HEAD~", "HEAD")).NewObjectId!;
            var options = new GitRepositoryOptions { MaxConcurrentReads = 2 };
            var a = await _trace.OpenAsync(temp.Path, options);
            var b = await _trace.OpenAsync(Path.Combine(temp.Path, ".git"), options);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var first = a.Objects.StreamBlobsAsync(new[] { blob }, deadline.Token).GetAsyncEnumerator();
            var second = b.Objects.StreamBlobsAsync(new[] { blob }, deadline.Token).GetAsyncEnumerator();
            try
            {
                Assert.True(await first.MoveNextAsync());
                Assert.True(await second.MoveNextAsync());
                using var stop = new CancellationTokenSource();
                var queued = b.Objects.ReadFileBytesAsync("HEAD", "a.txt", stop.Token);
                Assert.False(queued.IsCompleted);
                using var waiting = new CancellationTokenSource();
                var behind = a.Objects.ReadFileBytesAsync("HEAD", "a.txt", waiting.Token);
                Assert.False(behind.IsCompleted);
                waiting.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => behind);
                stop.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            }
            finally
            {
                await first.DisposeAsync();
                await second.DisposeAsync();
            }
            Assert.Equal("value", await a.Objects.ReadFileTextAsync("HEAD", "a.txt", cancellationToken: deadline.Token));
        }

        [Fact]
        public async Task ActiveLogStream_BlocksFetchAcrossInstancesUntilDisposed()
        {
            using var source = new TempDirectory();
            using var target = new TempDirectory();
            var origin = await _trace.InitializeAsync(source.Path);
            var sig = TempDirectory.DefaultSignature;
            var empty = new CommitOptions { AllowEmptyCommit = true };
            await origin.CommitAsync("base", sig, sig, empty);
            var repo = await GitRepository.CloneAsync(source.Path, target.Path, new CloneOptions { IsBare = true });
            var other = await _trace.OpenAsync(target.Path);
            var next = await origin.CommitAsync("next", sig, sig, empty);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var log = repo.Commits.StreamAsync(cancellationToken: timeout.Token).GetAsyncEnumerator();
            Task fetch;
            try
            {
                Assert.True(await log.MoveNextAsync());
                fetch = other.Network.FetchAsync(options: new FetchOptions { RefSpecs = new[] { "+refs/heads/*:refs/heads/*" } },
                    cancellationToken: timeout.Token);
                Assert.False(fetch.IsCompleted);
                using var stop = new CancellationTokenSource();
                var queued = repo.Diff.CompareRawAsync("HEAD", "HEAD", cancellationToken: stop.Token);
                Assert.False(queued.IsCompleted);
                stop.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            }
            finally
            {
                await log.DisposeAsync();
            }
            await fetch;
            Assert.Equal(next.Id, await repo.Commits.ResolveIdAsync("HEAD", timeout.Token));
            Assert.True((await repo.Maintenance.FsckAsync(cancellationToken: timeout.Token)).IsHealthy);
        }

        [Fact]
        public async Task IndexLockFile_ThrowsLockedFileException_AndRecoversAfterRemoval()
        {
            using var temp = new TempDirectory();
            var repo = await _trace.InitializeAsync(temp.Path);

            var filePath = Path.Combine(temp.Path, "hello.txt");
            File.WriteAllText(filePath, "data\n");

            var lockPath = Path.Combine(temp.Path, ".git", "index.lock");
            File.WriteAllText(lockPath, string.Empty);

            try
            {
                await Assert.ThrowsAsync<LockedFileException>(() => repo.StageAsync("hello.txt"));
            }
            finally
            {
                if (File.Exists(lockPath))
                {
                    File.Delete(lockPath);
                }
            }

            // Once lock is removed, staging succeeds normally
            await repo.StageAsync("hello.txt");
            Assert.Contains((await repo.RetrieveStatusAsync()).Added, e => e.FilePath == "hello.txt");
        }
    }
}
