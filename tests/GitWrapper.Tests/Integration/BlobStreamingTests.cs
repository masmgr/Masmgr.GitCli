using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class BlobStreamingTests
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
        public async Task StreamBlobs_AllowsEarlyExitAndReleasesTheReadSlot()
        {
            using var temp = new TempDirectory();
            var (_, first, last) = await CreateBlobsAsync(temp.Path);
            var ids = BatchIds(first, last);

            var repo = new GitRepository(temp.Path, new GitRepositoryOptions { MaxConcurrentReads = 1 });
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Assert.Equal(first, repo.Objects.StreamBlobs(ids).First().Key);
            await foreach (var pair in repo.Objects.StreamBlobsAsync(ids, deadline.Token))
            {
                Assert.Equal(first, pair.Key);
                break;
            }
            Assert.Empty((await repo.Objects.ReadBlobsBatchAsync(new[] { last }, deadline.Token))[last]!);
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
        public async Task ProcessBlobs_TimesOutWhileWaitingForTheCallback()
        {
            using var temp = new TempDirectory();
            var (_, _, last) = await CreateBlobsAsync(temp.Path);

            var timed = new GitRepository(temp.Path, new GitRepositoryOptions { DefaultTimeout = TimeSpan.FromSeconds(3) });
            Task? pending = null;
            await Assert.ThrowsAsync<TimeoutException>(() => timed.Objects.ProcessBlobsAsync(new[] { last },
                (_, _, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    pending = Task.Delay(TimeSpan.FromSeconds(15), token);
                    return pending;
                }));

            Assert.NotNull(pending);
            Assert.True(pending.IsCanceled, "The timeout did not cancel the callback's pending work.");
        }

        private static ObjectId[] BatchIds(ObjectId first, ObjectId last)
        {
            var missing = new ObjectId(new string('0', first.Sha.Length));
            return new[] { first, first, missing, last };
        }

        private static async Task<(GitRepository Repo, ObjectId First, ObjectId Last)> CreateBlobsAsync(string path)
        {
            var repo = await GitRepository.InitAsync(path);
            File.WriteAllBytes(Path.Combine(path, "data.bin"), new byte[150000]);
            File.WriteAllBytes(Path.Combine(path, "empty.bin"), Array.Empty<byte>());
            var result = await repo.ExecuteRawAsync(new[] { "hash-object", "-w", "--", "data.bin", "empty.bin" });
            var hashes = result.StandardOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return (repo, new ObjectId(hashes[0]), new ObjectId(hashes[1]));
        }
    }
}
