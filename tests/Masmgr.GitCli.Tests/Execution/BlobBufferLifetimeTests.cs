using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Operations;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Tests.Integration;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class BlobBufferLifetimeTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StreamBlobs_KeepsTheBufferUntilTheLastItemIsConsumed(bool streaming)
        {
            using var temp = new TempDirectory();
            var first = new ObjectId(new string('a', 40));
            var last = new ObjectId(new string('b', 40));
            // Keep the last byte outside the batch reader's initial read-ahead buffer.
            var payload = new string('x', 65536);
            var buffer = Encoding.ASCII.GetBytes($"{first.Sha} blob 1\na\n{last.Sha} blob {payload.Length}\n{payload}\n");
            var recorder = streaming ? new RecordingGitCommandExecutor.Streaming() : new RecordingGitCommandExecutor();
            recorder.BinaryOutputs["cat-file"] = buffer;
            recorder.Respond = request =>
            {
                if (request.CommandName() == "config")
                {
                    buffer[buffer.Length - 2] = (byte)'z';
                }
                return null;
            };

            var repo = OpenSingleReader(temp.Path, recorder);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await using var items = repo.Objects.StreamBlobsAsync(new[] { first, last }, deadline.Token).GetAsyncEnumerator();
            Assert.True(await items.MoveNextAsync());
            var write = repo.Config.SetAsync("test.key", "value", cancellationToken: deadline.Token);
            Assert.False(write.IsCompleted);
            Assert.True(await items.MoveNextAsync());
            var bytes = items.Current.Value!;
            Assert.False(write.IsCompleted);
            Assert.False(await items.MoveNextAsync());
            await write;

            Assert.Equal((byte)'z', buffer[buffer.Length - 2]);
            Assert.Equal(Encoding.ASCII.GetBytes(payload), bytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StreamBlobs_CancellationReleasesTheReadSlot(bool streaming)
        {
            using var temp = new TempDirectory();
            var id = new ObjectId(new string('a', 40));
            var recorder = streaming ? new RecordingGitCommandExecutor.Streaming() : new RecordingGitCommandExecutor();
            recorder.BinaryOutputs["cat-file"] = Encoding.ASCII.GetBytes($"{id.Sha} blob 1\na\n");
            var repo = OpenSingleReader(temp.Path, recorder);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);

            await using var items = repo.Objects.StreamBlobsAsync(new[] { id }, stop.Token).GetAsyncEnumerator();
            Assert.True(await items.MoveNextAsync());
            var nextRead = repo.Config.GetAsync("test.key", cancellationToken: deadline.Token);
            Assert.False(nextRead.IsCompleted);
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => items.MoveNextAsync().AsTask());
            await nextRead;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task StreamBlobs_EarlyDisposalReleasesAWaitingWriter(bool streaming)
        {
            using var temp = new TempDirectory();
            var first = new ObjectId(new string('a', 40));
            var last = new ObjectId(new string('b', 40));
            var recorder = streaming ? new RecordingGitCommandExecutor.Streaming() : new RecordingGitCommandExecutor();
            recorder.BinaryOutputs["cat-file"] = Encoding.ASCII.GetBytes($"{first.Sha} blob 1\na\n{last.Sha} blob 1\nb\n");
            var repo = OpenSingleReader(temp.Path, recorder);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));

            Task write;
            await using (var items = repo.Objects.StreamBlobsAsync(new[] { first, last }, deadline.Token).GetAsyncEnumerator())
            {
                Assert.True(await items.MoveNextAsync());
                write = repo.Config.SetAsync("test.key", "value", cancellationToken: deadline.Token);
                Assert.False(write.IsCompleted);
                Assert.Equal("cat-file", Assert.Single(recorder.Requests).CommandName());
            }
            await write;
            Assert.Single(recorder.Requests, request => request.CommandName() == "config");
        }

        [Fact]
        public async Task ReadFileText_HoldsTheReadSlotThroughDecoding()
        {
            using var temp = new TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: "text");
            var repo = OpenSingleReader(temp.Path, recorder);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            Task? nextRead = null;
            var encoding = new ObservedEncoding(() =>
            {
                nextRead = repo.Config.GetAsync("test.key", cancellationToken: deadline.Token);
                Assert.False(nextRead.IsCompleted);
            });

            Assert.Equal("text", await repo.Objects.ReadFileTextAsync("HEAD", "file", encoding, deadline.Token));
            Assert.NotNull(nextRead);
            await nextRead;
        }

        private static GitRepository OpenSingleReader(string path, RecordingGitCommandExecutor recorder)
        {
            var options = new GitRepositoryOptions { CommandExecutor = recorder, MaxConcurrentReads = 1 };
            var location = RepositoryLocation.ForDestination(path, bare: false);
            return new GitRepository(GitRepositoryContext.ForRepository(location, new RepositorySettings(options)));
        }

        private sealed class ObservedEncoding(Action onDecode) : UTF8Encoding
        {
            public override Decoder GetDecoder()
            {
                onDecode();
                return base.GetDecoder();
            }
        }
    }
}
