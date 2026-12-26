using System;
using System.Collections.Generic;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses output of <c>git submodule status</c>.
    /// </summary>
    public static class SubmoduleParser
    {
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
                if (line.Length < 43)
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

                var pathAndDescribe = rest.Substring(firstSpace + 1).Trim();
                string path;
                string? describe = null;

                var openParen = pathAndDescribe.LastIndexOf(" (", StringComparison.Ordinal);
                if (openParen > 0 && pathAndDescribe.EndsWith(")", StringComparison.Ordinal))
                {
                    path = pathAndDescribe.Substring(0, openParen);
                    describe = pathAndDescribe.Substring(openParen + 2, pathAndDescribe.Length - openParen - 3);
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
