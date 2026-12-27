using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal static class TreeBatchLookup
    {
        // Null IDs request a path-based cat-file batch. Keep a resolved tree even
        // when a later query cannot supply every ID, so fallback reads the same tree.
        internal static async Task<(string Revision, IReadOnlyList<ObjectId>? Ids)> ResolveAsync(
            GitRepositoryContext context, string revision, IReadOnlyList<TreePath> paths, CancellationToken token)
        {
            var queries = TreeQueryPlanner.Plan(revision, paths);
            if (queries == null)
            {
                return (revision, null);
            }

            if (queries.Count > 1)
            {
                var resolved = await context.QueryAsync(new[] { "rev-parse", "--verify", revision + "^{tree}" },
                    throwOnNonZeroExitCode: false, cancellationToken: token).ConfigureAwait(false);
                if (!resolved.IsSuccess || !ObjectId.TryParse(resolved.StandardOutput, out var treeId))
                {
                    return (revision, null);
                }

                revision = treeId!.Sha;
            }

            var ids = new List<ObjectId>(paths.Count);
            foreach (var query in queries)
            {
                token.ThrowIfCancellationRequested();
                var args = new List<string> { "--literal-pathspecs", "ls-tree", "--full-tree", "-z", revision, "--" };
                args.AddRange(query);
                var tree = await context.QueryAsync(args, throwOnNonZeroExitCode: false, cancellationToken: token).ConfigureAwait(false);
                if (!tree.IsSuccess || !TryAppendIds(query, tree.StandardOutput, ids))
                {
                    return (revision, null);
                }
            }

            return (revision, ids);
        }

        private static bool TryAppendIds(List<string> paths, string output, List<ObjectId> ids)
        {
            var byPath = TreeParser.ParseBlobs(output);
            foreach (var path in paths)
            {
                // Missing paths and non-blob entries need cat-file's lookup semantics.
                if (!byPath.TryGetValue(path, out var id))
                {
                    return false;
                }
                ids.Add(id);
            }
            return true;
        }
    }
}
