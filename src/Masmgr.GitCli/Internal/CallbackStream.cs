using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Masmgr.GitCli.Internal
{
    // A producer publishes one item and waits for the consumer to advance or dispose.
    internal static class CallbackStream
    {
        internal static async IAsyncEnumerable<T> ReadAsync<T>(
            Func<Func<T, CancellationToken, Task>, CancellationToken, Task> produce,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var next = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            async Task PublishAsync(T item, CancellationToken token)
            {
                var gate = resume;
                using var registration = token.Register(() => gate.TrySetCanceled());
                next.SetResult(item);
                await gate.Task.ConfigureAwait(false);
            }

            var producer = produce(PublishAsync, stop.Token);
            bool completed = false;
            try
            {
                while (await Task.WhenAny(next.Task, producer).ConfigureAwait(false) == next.Task)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return await next.Task.ConfigureAwait(false);
                    next = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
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
