using System;
using System.Collections.Generic;
using System.Threading;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    // Adapt the callback-based batch reader to a one-item-at-a-time async sequence.
    internal static class BlobStreamAdapter
    {
        internal static IAsyncEnumerable<KeyValuePair<ObjectId, byte[]?>> StreamAsync(
            GitRepositoryContext context,
            IEnumerable<ObjectId> objectIds, CancellationToken cancellationToken = default) =>
            CallbackStream.ReadAsync<KeyValuePair<ObjectId, byte[]?>>((publish, stop) =>
                BlobBatchExecutor.ProcessAsync(context, objectIds, async (id, stream, token) =>
                {
                    var bytes = await BlobBatchReader.BufferAsync(stream, context.CreateReadBudget(batch: false), token).ConfigureAwait(false);
                    await publish(new KeyValuePair<ObjectId, byte[]?>(id, bytes), token).ConfigureAwait(false);
                }, stop), cancellationToken);
    }
}
