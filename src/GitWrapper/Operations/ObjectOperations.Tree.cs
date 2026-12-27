using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    public sealed partial class ObjectOperations
    {
        // Amortize the extra Git process and leave room for quoting and Git's global options.
        private const int TreeQueryThreshold = 256;
        private const int TreeArgumentBudget = 24000;

        private static List<List<string>>? BuildTreeQueries(string revision, List<string> paths)
        {
            var queries = new List<List<string>>();
            int budget = TreeArgumentBudget - revision.Length * 2;
            int remaining = 0;
            foreach (var path in paths)
            {
                var normalized = NormalizeGitPath(path);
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

        private async Task<bool> TryReadTreeAsync(string revision, List<string> paths,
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
                var resolved = await _context.RunAsync(new[] { "rev-parse", "--verify", revision + "^{tree}" },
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
                var tree = await _context.RunAsync(args, throwOnNonZeroExitCode: false, cancellationToken: token).ConfigureAwait(false);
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

            var blobs = await ReadBlobsCoreAsync(ids, budget, token).ConfigureAwait(false);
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
