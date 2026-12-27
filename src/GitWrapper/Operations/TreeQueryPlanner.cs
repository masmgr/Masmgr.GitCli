using System;
using System.Collections.Generic;
using GitWrapper.Internal;

namespace GitWrapper.Operations
{
    internal static class TreeQueryPlanner
    {
        // Amortize the extra Git process and leave room for quoting and Git's global options.
        private const int TreeQueryThreshold = 256;
        private const int TreeArgumentBudget = 24000;

        internal static List<List<string>>? Plan(string revision, IReadOnlyList<string> paths)
        {
            if (paths.Count < TreeQueryThreshold || revision.IndexOf(':') >= 0)
            {
                return null;
            }

            var queries = new List<List<string>>();
            int budget = TreeArgumentBudget - revision.Length * 2;
            int remaining = 0;
            foreach (var path in paths)
            {
                var normalized = RepositoryPaths.NormalizeTreePath(path);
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
    }
}
