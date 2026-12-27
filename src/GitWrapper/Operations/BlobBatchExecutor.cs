using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal static class BlobBatchExecutor
    {
        private static readonly string[] Arguments = { "cat-file", "--batch", "--buffer" };

        internal static async Task<IReadOnlyDictionary<ObjectId, byte[]?>> ReadAsync(
            GitRepositoryContext context,
            IEnumerable<ObjectId> objectIds, BlobReadBudget budget, CancellationToken cancellationToken)
        {
            var results = new Dictionary<ObjectId, byte[]?>();
            await ProcessAsync(context, objectIds, async (id, stream, token) =>
            {
                results.Add(id, await BlobBatchReader.BufferAsync(stream, budget, token).ConfigureAwait(false));
            }, cancellationToken).ConfigureAwait(false);
            return results;
        }

        internal static async Task ProcessAsync(GitRepositoryContext context, IEnumerable<ObjectId> objectIds,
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

            await RunAsync(context, input.ToString(), (output, token) =>
                BlobBatchReader.ReadAsync(output, ids, process, token), cancellationToken).ConfigureAwait(false);
        }

        internal static async Task RunAsync(GitRepositoryContext context, string input,
            Func<Stream, CancellationToken, Task<bool>> read,
            CancellationToken cancellationToken)
        {
            bool complete = false;
            await context.ReadOutputAsync(Arguments, input, async (output, token) =>
            {
                complete = await read(output, token).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            if (!complete)
            {
                throw new InvalidDataException("Truncated blob header.");
            }
        }
    }
}
