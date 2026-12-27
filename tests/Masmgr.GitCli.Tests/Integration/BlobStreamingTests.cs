using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;
using Xunit.Abstractions;

namespace Masmgr.GitCli.Tests.Integration
{
    public class BlobStreamingTests(ITestOutputHelper output)
    {
        [Fact]
        public async Task ProcessBlobs_DrainsPartialReadsAndDisposesEachStream()
        {
            using var temp = new TempDirectory();
            var (repo, first, last) = await CreateBlobsAsync(temp.Path);
            var ids = BatchIds(first, last);

            Stream? retained = null;
            var visited = new List<ObjectId>();
            repo.Objects.ProcessBlobs(ids, (id, stream) =>
            {
                visited.Add(id);
                if (id == first)
                {
                    retained = stream;
                    Assert.Equal(0, stream!.ReadByte());
                }
                else if (id == last)
                {
                    Assert.Equal(-1, stream!.ReadByte());
                }
                else
                {
                    Assert.Null(stream);
                }
            });
            Assert.False(retained!.CanRead);
            Assert.Equal(ids.Distinct(), visited);
        }

        [Fact]
        public async Task StreamBlobs_ReturnsDistinctIdsInOrderWithBatchContents()
        {
            using var temp = new TempDirectory();
            var (repo, first, last) = await CreateBlobsAsync(temp.Path);
            var ids = BatchIds(first, last);

            var batch = repo.Objects.ReadBlobsBatch(ids);
            var visited = new List<ObjectId>();
            await foreach (var pair in repo.Objects.StreamBlobsAsync(ids))
            {
                visited.Add(pair.Key);
                Assert.Equal(batch[pair.Key], pair.Value);
            }
            Assert.Equal(ids.Distinct(), visited);
        }

        [Fact]
        public Task StreamBlobs_ReleasesTheReadSlotAfterFirst() =>
            AssertEarlyExitAsync((repo, ids, _) => Task.FromResult(repo.Objects.StreamBlobs(ids).First().Key));

        [Fact]
        public Task StreamBlobsAsync_ReleasesTheReadSlotAfterEarlyReturn() =>
            AssertEarlyExitAsync(async (repo, ids, token) =>
            {
                await foreach (var pair in repo.Objects.StreamBlobsAsync(ids, token))
                {
                    return pair.Key;
                }
                throw new InvalidOperationException("Expected at least one blob.");
            });

        private async Task AssertEarlyExitAsync(Func<GitRepository, ObjectId[], CancellationToken, Task<ObjectId>> readFirst)
        {
            using var temp = new TempDirectory();
            var trace = new ConcurrencyTestTrace(output);
            var options = new GitRepositoryOptions
            {
                MaxConcurrentReads = 1,
                CommandExecutor = new ObservedGitCommandExecutor(trace, "blob reader")
            };
            var (repo, first, last) = await trace.RunAsync("prepare blobs", token => CreateBlobsAsync(temp.Path, options, token));
            var ids = BatchIds(first, last);

            var actual = await trace.RunAsync("read first blob and dispose enumerator", token => readFirst(repo, ids, token), 30);
            Assert.Equal(first, actual);
            var batch = await trace.RunAsync("reacquire the only read slot", token =>
                repo.Objects.ReadBlobsBatchAsync(new[] { last }, token), 30);
            Assert.Empty(batch[last]!);
        }

        [Fact]
        public async Task ProcessBlobs_PropagatesCallbackExceptions()
        {
            using var temp = new TempDirectory();
            var (repo, first, last) = await CreateBlobsAsync(temp.Path);
            var ids = BatchIds(first, last);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Objects.ProcessBlobsAsync(ids,
                (_, _, _) => throw new InvalidOperationException("callback")));
            Assert.Equal("callback", error.Message);
        }

        [Fact]
        public async Task ProcessBlobs_ObservesCancellationInsideCallback()
        {
            using var temp = new TempDirectory();
            var (repo, first, last) = await CreateBlobsAsync(temp.Path);
            var ids = BatchIds(first, last);

            using var stop = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repo.Objects.ProcessBlobsAsync(ids,
                (_, _, _) => { stop.Cancel(); return Task.CompletedTask; }, stop.Token));
        }

        [Fact]
        public async Task ProcessBlobs_CallerCancellationReachesAPendingCallback()
        {
            using var temp = new TempDirectory();
            var (repo, _, last) = await CreateBlobsAsync(temp.Path);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                RunPendingCallbackAsync(repo, last, cancelOnStart: true));
        }

        [Fact]
        public async Task ProcessBlobs_TimesOutWhileWaitingForTheCallback()
        {
            using var temp = new TempDirectory();
            var (_, _, last) = await CreateBlobsAsync(temp.Path);
            var timed = new GitRepository(temp.Path, new GitRepositoryOptions { DefaultTimeout = TimeSpan.FromSeconds(3) });

            await Assert.ThrowsAsync<TimeoutException>(() =>
                RunPendingCallbackAsync(timed, last, cancelOnStart: false));
        }

        private async Task RunPendingCallbackAsync(GitRepository repo, ObjectId id, bool cancelOnStart)
        {
            using var caller = new CancellationTokenSource();
            using var watchdog = new CancellationTokenSource();
            var deadline = Task.Delay(TimeSpan.FromSeconds(30), watchdog.Token);
            var elapsed = Stopwatch.StartNew();
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            async Task WaitForCancellationAsync(CancellationToken token)
            {
                output.WriteLine($"Callback entered at {elapsed.Elapsed}.");
                token.ThrowIfCancellationRequested();
                using var registration = token.Register(() =>
                {
                    output.WriteLine($"Callback token canceled at {elapsed.Elapsed}.");
                    pending.TrySetCanceled(token);
                });
                started.SetResult(true);
                try
                {
                    await pending.Task;
                }
                finally
                {
                    output.WriteLine($"Callback finished at {elapsed.Elapsed} with pending task {pending.Task.Status}.");
                }
            }

            var processing = repo.Objects.ProcessBlobsAsync(new[] { id },
                (_, _, token) => WaitForCancellationAsync(token), caller.Token);
            try
            {
                var first = await Task.WhenAny(started.Task, processing, deadline);
                Assert.True(first == started.Task, $"Callback did not start waiting. Command status was {processing.Status}.");
                if (cancelOnStart)
                {
                    caller.Cancel();
                }

                var completed = await Task.WhenAny(processing, deadline);
                Assert.True(completed == processing, $"Command did not finish. Callback wait was {pending.Task.Status}.");
                Assert.True(pending.Task.IsCanceled, "Command ended without canceling the pending callback.");
                await processing;
            }
            finally
            {
                output.WriteLine($"Command status at {elapsed.Elapsed} was {processing.Status}.");
                watchdog.Cancel();
                // Unblock the callback even if token propagation regresses.
                pending.TrySetResult(false);
                caller.Cancel();
            }
        }

        private static ObjectId[] BatchIds(ObjectId first, ObjectId last)
        {
            var missing = new ObjectId(new string('0', first.Sha.Length));
            return new[] { first, first, missing, last };
        }

        private static async Task<(GitRepository Repo, ObjectId First, ObjectId Last)> CreateBlobsAsync(
            string path, GitRepositoryOptions? options = null, CancellationToken token = default)
        {
            var repo = await GitRepository.InitAsync(path, repositoryOptions: options, cancellationToken: token);
            File.WriteAllBytes(Path.Combine(path, "data.bin"), new byte[150000]);
            File.WriteAllBytes(Path.Combine(path, "empty.bin"), Array.Empty<byte>());
            var result = await repo.ExecuteRawAsync(new[] { "hash-object", "-w", "--", "data.bin", "empty.bin" }, cancellationToken: token);
            var hashes = result.StandardOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return (repo, new ObjectId(hashes[0]), new ObjectId(hashes[1]));
        }
    }
}
