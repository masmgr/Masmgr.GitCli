using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal static class FileBatchReader
    {
        private const int EstimatedCharactersPerSpec = 64;
        // Amortize the extra Git process and leave room for quoting and Git's global options.
        private const int TreeQueryThreshold = 256;
        private const int TreeArgumentBudget = 24000;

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
            if (individual.Count > 0)
            {
                var reader = new FileContentReader(lease.Context);
                foreach (var path in individual)
                {
                    results[path] = await reader.ReadBytesAsync(revisionSpec, path, budget, cancellationToken).ConfigureAwait(false);
                }
            }
            if (batch.Count == 0)
            {
                return results;
            }

            if (batch.Count >= TreeQueryThreshold && revisionSpec.IndexOf(':') < 0)
            {
                if (await TryReadTreeAsync(lease.Context, revisionSpec, batch, results, budget, cancellationToken).ConfigureAwait(false))
                {
                    return results;
                }
            }

            var specs = new List<string>(batch.Count);
            var stdinBuilder = new StringBuilder(batch.Count * EstimatedCharactersPerSpec);
            foreach (var path in batch)
            {
                var spec = FileContentReader.BuildObjectSpec(revisionSpec, path);
                specs.Add(spec);
                stdinBuilder.Append(spec).Append('\n');
            }
            await BlobBatchExecutor.RunAsync(lease.Context, stdinBuilder.ToString(), (output, token) =>
                BlobBatchReader.ReadPathsAsync(output, batch, specs, results, budget, token), cancellationToken).ConfigureAwait(false);
            return results;
        }

        private static (List<string> Batch, List<string> Individual) PartitionPaths(
            IEnumerable<string> filePaths, CancellationToken cancellationToken)
        {
            var uniquePaths = filePaths
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.Ordinal);
            var batch = new List<string>();
            var individual = new List<string>();

            foreach (var path in uniquePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (path.IndexOf('\0') >= 0)
                {
                    throw new ArgumentException("File paths cannot contain NUL.", nameof(filePaths));
                }

                if (path.IndexOfAny(ParserPrimitives.LineSeparators) >= 0)
                {
                    individual.Add(path);
                    continue;
                }

                batch.Add(path);
            }

            return (batch, individual);
        }

        private static List<List<string>>? BuildTreeQueries(string revision, List<string> paths)
        {
            var queries = new List<List<string>>();
            int budget = TreeArgumentBudget - revision.Length * 2;
            int remaining = 0;
            foreach (var path in paths)
            {
                var normalized = FileContentReader.NormalizeGitPath(path);
                int cost = normalized.Length + 3; // Quotes and space.
                if (cost > budget || normalized.Length == 0 || normalized.IndexOf('"') >= 0 ||
                    normalized.StartsWith("./", StringComparison.Ordinal) || normalized.StartsWith("../", StringComparison.Ordinal) ||
                    normalized.EndsWith("/", StringComparison.Ordinal))
                {
                    return null;
                }
                if (remaining < cost)
                {
                    queries.Add(new List<string>());
                    remaining = budget;
                }
                queries[queries.Count - 1].Add(normalized);
                remaining -= cost;
            }
            return queries;
        }

        private static async Task<bool> TryReadTreeAsync(GitRepositoryContext context, string revision, List<string> paths,
            Dictionary<string, byte[]?> results, BlobReadBudget budget, CancellationToken token)
        {
            var queries = BuildTreeQueries(revision, paths);
            if (queries == null)
            {
                return false;
            }

            if (queries.Count > 1)
            {
                // Pin all chunks to the same tree even if a different Git client moves the ref.
                var resolved = await context.QueryAsync(new[] { "rev-parse", "--verify", revision + "^{tree}" },
                    throwOnNonZeroExitCode: false, cancellationToken: token).ConfigureAwait(false);
                if (!resolved.IsSuccess || !ObjectId.TryParse(resolved.StandardOutput, out var treeId))
                {
                    return false;
                }
                revision = treeId!.Sha;
            }

            var ids = new List<ObjectId>(paths.Count);
            foreach (var query in queries)
            {
                var args = new List<string> { "--literal-pathspecs", "ls-tree", "--full-tree", "-z", revision, "--" };
                args.AddRange(query);
                var tree = await context.QueryAsync(args, throwOnNonZeroExitCode: false, cancellationToken: token).ConfigureAwait(false);
                if (!tree.IsSuccess)
                {
                    return false;
                }

                var byPath = TreeParser.ParseBlobs(tree.StandardOutput);
                foreach (var path in query)
                {
                    // Preserve cat-file semantics for missing entries, directories and unusual paths.
                    if (!byPath.TryGetValue(path, out var id))
                    {
                        return false;
                    }
                    ids.Add(id);
                }
            }

            var blobs = await BlobBatchExecutor.ReadAsync(context, ids, budget, token).ConfigureAwait(false);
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
                results[paths[i]] = bytes;
            }
            return true;
        }
    }
}
