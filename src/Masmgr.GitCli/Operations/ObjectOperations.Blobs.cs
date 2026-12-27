using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Operations
{
    public sealed partial class ObjectOperations
    {
        /// <summary>Reads each distinct blob once. Missing IDs map to null.</summary>
        public Task<IReadOnlyDictionary<ObjectId, byte[]?>> ReadBlobsBatchAsync(
            IEnumerable<ObjectId> objectIds, CancellationToken cancellationToken = default) =>
            BlobBatchExecutor.ReadAsync(_context, objectIds, _context.CreateReadBudget(batch: true), cancellationToken);

        /// <summary>Synchronous wrapper for <see cref="ReadBlobsBatchAsync"/>.</summary>
        public IReadOnlyDictionary<ObjectId, byte[]?> ReadBlobsBatch(IEnumerable<ObjectId> objectIds) =>
            SyncRunner.Run(() => ReadBlobsBatchAsync(objectIds));

        /// <summary>Processes distinct IDs in input order. Streams expire when the callback returns.
        /// Missing blobs have a null stream. The built-in executor's timeout includes callback time.</summary>
        public Task ProcessBlobsAsync(IEnumerable<ObjectId> objectIds,
            Func<ObjectId, Stream?, CancellationToken, Task> process, CancellationToken cancellationToken = default) =>
            BlobBatchExecutor.ProcessAsync(_context, objectIds, process, cancellationToken);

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
        /// The built-in executor's timeout includes time spent between iterations.</summary>
        public IAsyncEnumerable<KeyValuePair<ObjectId, byte[]?>> StreamBlobsAsync(
            IEnumerable<ObjectId> objectIds, CancellationToken cancellationToken = default) =>
            BlobStreamAdapter.StreamAsync(_context, objectIds, cancellationToken);
    }
}
