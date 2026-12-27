using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal static class FileBatchReader
    {
        internal static async Task<IReadOnlyDictionary<string, byte[]?>> ReadAsync(
            GitRepositoryContext context,
            string revisionSpec,
            IEnumerable<string> filePaths,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            Guard.NotNull(filePaths, nameof(filePaths));

            cancellationToken.ThrowIfCancellationRequested();
            if (revisionSpec.IndexOfAny(ParserPrimitives.LineSeparators) >= 0)
            {
                throw new ArgumentException("Batch revisions cannot contain line breaks.", nameof(revisionSpec));
            }

            var budget = context.CreateReadBudget(batch: true);
            var results = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
            var (batch, individual) = PartitionPaths(filePaths, cancellationToken);
            if (batch.Count == 0 && individual.Count == 0)
            {
                return results;
            }

            // Enumerate caller-supplied paths before entering the gate. Keep the same read
            // slot across individual paths, tree queries and any fallback to cat-file.
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var locked = lease.Context;
            var (revision, ids) = await TreeBatchLookup.ResolveAsync(locked, revisionSpec, batch, cancellationToken).ConfigureAwait(false);
            if (individual.Count > 0)
            {
                var reader = new FileContentReader(locked);
                foreach (var path in individual)
                {
                    var spec = path.ToObjectSpec(revision);
                    var bytes = await reader.ReadBytesBySpecAsync(spec, budget, cancellationToken).ConfigureAwait(false);
                    // A custom executor can reuse its buffer on the next call. The budget already counts this path.
                    results[path.Original] = bytes != null && !locked.SupportsStreamingReads ? (byte[])bytes.Clone() : bytes;
                }
            }
            if (ids != null)
            {
                var blobs = await BlobBatchExecutor.ReadAsync(locked, ids, budget, cancellationToken).ConfigureAwait(false);
                AssignBlobs(batch, ids, blobs, results, budget);
            }
            else if (batch.Count > 0)
            {
                await BlobBatchExecutor.ReadPathsAsync(locked, revision, batch, results, budget, cancellationToken).ConfigureAwait(false);
            }

            return results;
        }

        private static (List<TreePath> Batch, List<TreePath> Individual) PartitionPaths(
            IEnumerable<string> filePaths, CancellationToken cancellationToken)
        {
            var uniquePaths = new HashSet<string>(StringComparer.Ordinal);
            var batch = new List<TreePath>();
            var individual = new List<TreePath>();

            foreach (var original in filePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!uniquePaths.Add(original))
                {
                    continue;
                }

                var path = new TreePath(original, nameof(filePaths));
                if (path.Normalized.IndexOfAny(ParserPrimitives.LineSeparators) >= 0)
                {
                    individual.Add(path);
                    continue;
                }

                batch.Add(path);
            }

            return (batch, individual);
        }

        private static void AssignBlobs(List<TreePath> paths, IReadOnlyList<ObjectId> ids,
            IReadOnlyDictionary<ObjectId, byte[]?> blobs, Dictionary<string, byte[]?> results, BlobReadBudget budget)
        {
            var assigned = new HashSet<ObjectId>();
            for (int i = 0; i < paths.Count; i++)
            {
                var id = ids[i];
                var bytes = blobs[id];
                // Callers can modify each returned array independently.
                if (bytes != null && !assigned.Add(id))
                {
                    budget.Reserve(bytes.LongLength);
                    bytes = (byte[])bytes.Clone();
                }
                results[paths[i].Original] = bytes;
            }
        }
    }
}
