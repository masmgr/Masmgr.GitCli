using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    // Adapt the callback-based batch reader to a one-item-at-a-time async sequence.
    internal static class BlobStreamAdapter
    {
        internal static async IAsyncEnumerable<KeyValuePair<ObjectId, byte[]?>> StreamAsync(
            GitRepositoryContext context,
            IEnumerable<ObjectId> objectIds, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var next = new TaskCompletionSource<KeyValuePair<ObjectId, byte[]?>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            // Hand off one result at a time. The producer cannot advance until the consumer
            // requests the next item or disposes the enumerator.
            var producer = BlobBatchExecutor.ProcessAsync(context, objectIds, async (id, stream, token) =>
            {
                var bytes = await BlobBatchReader.BufferAsync(stream, context.CreateReadBudget(batch: false), token).ConfigureAwait(false);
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
