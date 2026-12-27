using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    public sealed partial class ObjectOperations
    {
        /// <summary>Reads each distinct blob once. Missing IDs map to null.</summary>
        public async Task<IReadOnlyDictionary<ObjectId, byte[]?>> ReadBlobsBatchAsync(
            IEnumerable<ObjectId> objectIds, CancellationToken cancellationToken = default)
        {
            var results = new Dictionary<ObjectId, byte[]?>();
            await ProcessBlobsAsync(objectIds, async (id, stream, token) =>
            {
                results.Add(id, await BufferAsync(stream, token).ConfigureAwait(false));
            }, cancellationToken).ConfigureAwait(false);
            return results;
        }

        /// <summary>Synchronous wrapper for <see cref="ReadBlobsBatchAsync"/>.</summary>
        public IReadOnlyDictionary<ObjectId, byte[]?> ReadBlobsBatch(IEnumerable<ObjectId> objectIds) =>
            SyncRunner.Run(() => ReadBlobsBatchAsync(objectIds));

        private static async Task<byte[]?> BufferAsync(Stream? stream, CancellationToken token)
        {
            if (stream == null)
            {
                return null;
            }
            var bytes = new byte[checked((int)stream.Length)];
            int offset = 0;
            while (offset < bytes.Length)
            {
                offset += await BlobBatchReader.ReadBytesAsync(stream, bytes, offset, bytes.Length - offset, token).ConfigureAwait(false);
            }
            return bytes;
        }

        /// <summary>Processes distinct IDs in input order. Streams expire when the callback returns.
        /// Missing blobs have a null stream. Command timeout includes callback time.</summary>
        public async Task ProcessBlobsAsync(IEnumerable<ObjectId> objectIds,
            Func<ObjectId, Stream?, CancellationToken, Task> process, CancellationToken cancellationToken = default)
        {
            Guard.NotNull(objectIds, nameof(objectIds));
            Guard.NotNull(process, nameof(process));
            cancellationToken.ThrowIfCancellationRequested();
            var ids = new List<ObjectId>();
            var seen = new HashSet<ObjectId>();
            var input = new StringBuilder();
            foreach (var id in objectIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (seen.Add(Guard.NotNull(id, nameof(objectIds))))
                {
                    ids.Add(id);
                    input.Append(id.Sha).Append('\n');
                }
            }
            if (ids.Count == 0)
            {
                return;
            }

            await RunBatchAsync(input.ToString(), (output, token) =>
                BlobBatchReader.ReadAsync(output, ids, process, token), cancellationToken).ConfigureAwait(false);
        }

        private async Task RunBatchAsync(string input, Func<Stream, CancellationToken, Task<bool>> read,
            CancellationToken cancellationToken)
        {
            bool complete = false;
            if (_context.Executor is CliWrapGitCommandExecutor executor)
            {
                var request = new GitCommandRequest(CatFileBatchArgs, _context.WorkingDirectory, input);
                var target = PipeTarget.Create(async (output, token) =>
                {
                    complete = await read(output, token).ConfigureAwait(false);
                });
                using var lease = await _context.EnterAsync(CatFileBatchArgs, cancellationToken).ConfigureAwait(false);
                await executor.ExecutePipeAsync(request, target, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                // Existing custom executors expose buffered binary output only for pull-based reads.
                var result = await _context.RunBinaryAsync(CatFileBatchArgs, input, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!result.IsSuccess)
                {
                    throw GitRepositoryContext.CreateClassifiedException(result, CatFileBatchArgs);
                }
                using var buffer = new MemoryStream(result.StandardOutput, writable: false);
                complete = await read(buffer, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!complete)
            {
                throw new InvalidDataException("Truncated blob header.");
            }
        }

        /// <summary>Processes distinct blobs synchronously. Each stream is valid only inside the callback.</summary>
        public void ProcessBlobs(IEnumerable<ObjectId> objectIds, Action<ObjectId, Stream?> process)
        {
            Guard.NotNull(process, nameof(process));
            SyncRunner.Run(() => ProcessBlobsAsync(objectIds, (id, stream, _) =>
            {
                process(id, stream);
                return Task.CompletedTask;
            }));
        }

        /// <summary>Enumerates one buffered blob at a time, with null values for missing IDs.</summary>
        public IEnumerable<KeyValuePair<ObjectId, byte[]?>> StreamBlobs(IEnumerable<ObjectId> objectIds)
        {
            var blobs = StreamBlobsAsync(objectIds).GetAsyncEnumerator();
            try
            {
                while (SyncRunner.Run(() => blobs.MoveNextAsync().AsTask()))
                {
                    yield return blobs.Current;
                }
            }
            finally
            {
                SyncRunner.Run(() => blobs.DisposeAsync().AsTask());
            }
        }

        /// <summary>Yields one buffered blob per distinct ID in order. Missing values are null.
        /// The command timeout includes time spent between iterations.</summary>
        public async IAsyncEnumerable<KeyValuePair<ObjectId, byte[]?>> StreamBlobsAsync(
            IEnumerable<ObjectId> objectIds, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var next = new TaskCompletionSource<KeyValuePair<ObjectId, byte[]?>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            // Hand off one result at a time. The producer cannot advance until the consumer
            // requests the next item or disposes the enumerator.
            var producer = ProcessBlobsAsync(objectIds, async (id, stream, token) =>
            {
                var bytes = await BufferAsync(stream, token).ConfigureAwait(false);
                var gate = resume;
                using var registration = token.Register(() => gate.TrySetCanceled());
                next.SetResult(new KeyValuePair<ObjectId, byte[]?>(id, bytes));
                await gate.Task.ConfigureAwait(false);
            }, stop.Token);

            bool completed = false;
            try
            {
                while (await Task.WhenAny(next.Task, producer).ConfigureAwait(false) == next.Task)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return await next.Task.ConfigureAwait(false);
                    next = new TaskCompletionSource<KeyValuePair<ObjectId, byte[]?>>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var gate = resume;
                    resume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    gate.TrySetResult(true);
                }
                completed = true;
            }
            finally
            {
                stop.Cancel();
                resume.TrySetCanceled(stop.Token);
                try
                {
                    await producer.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!completed && !cancellationToken.IsCancellationRequested)
                {
                    // Early disposal stops the pending callback.
                }
            }
        }
    }
}
