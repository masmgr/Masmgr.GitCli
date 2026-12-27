using System;
using System.Collections.Generic;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Parses output of <c>git submodule status</c>.
    /// </summary>
    public static class SubmoduleParser
    {
        // Status marker, shortest object ID, space and at least one path character.
        private const int MinimumLineLength = 1 + ObjectId.Sha1Length + 1 + 1;
        private const string DescribePrefix = " (";

        /// <summary>Parses <c>git submodule status</c> output into <see cref="SubmoduleInfo"/> items.</summary>
        public static IReadOnlyList<SubmoduleInfo> Parse(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<SubmoduleInfo>();
            }

            var lines = output.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            var results = new List<SubmoduleInfo>(lines.Length);

            foreach (var line in lines)
            {
                if (line.Length < MinimumLineLength)
                {
                    continue;
                }

                var status = MapPrefix(line[0]);
                var rest = line.Substring(1);
                var firstSpace = rest.IndexOf(' ');
                if (firstSpace <= 0)
                {
                    continue;
                }

                var shaStr = rest.Substring(0, firstSpace);
                if (!ObjectId.TryParse(shaStr, out var commitId) || commitId == null)
                {
                    continue;
                }

                var pathAndDescribe = rest.Substring(firstSpace + 1);
                string path;
                string? describe = null;

                // Git omits the description for uninitialized and conflicted modules.
                var openParen = status is SubmoduleStatus.Initialized or SubmoduleStatus.Modified
                    ? pathAndDescribe.LastIndexOf(DescribePrefix, StringComparison.Ordinal)
                    : -1;
                if (openParen > 0 && pathAndDescribe.EndsWith(")", StringComparison.Ordinal))
                {
                    path = pathAndDescribe.Substring(0, openParen);
                    var start = openParen + DescribePrefix.Length;
                    describe = pathAndDescribe.Substring(start, pathAndDescribe.Length - start - 1);
                }
                else
                {
                    path = pathAndDescribe;
                }

                results.Add(new SubmoduleInfo(path, commitId, status, describe));
            }

            return results;
        }

        private static SubmoduleStatus MapPrefix(char prefix) => prefix switch
        {
            '-' => SubmoduleStatus.Uninitialized,
            '+' => SubmoduleStatus.Modified,
            'U' => SubmoduleStatus.MergeConflict,
            _ => SubmoduleStatus.Initialized
        };
    }
}
