using System;
using System.Collections.Generic;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses output of: git remote -v
    /// </summary>
    public static class RemoteParser
    {
        /// <summary>Parses <c>git remote -v</c> output into <see cref="Remote"/> instances.</summary>
        public static IReadOnlyList<Remote> Parse(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<Remote>();
            }

            var fetchUrls = new Dictionary<string, string>(StringComparer.Ordinal);
            var pushUrls = new Dictionary<string, string>(StringComparer.Ordinal);
            var order = new List<string>();

            var lines = output.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var tabIndex = line.IndexOf('\t');
                if (tabIndex <= 0)
                {
                    continue;
                }

                var name = line.Substring(0, tabIndex);
                var rest = line.Substring(tabIndex + 1).Trim();

                if (!fetchUrls.ContainsKey(name) && !pushUrls.ContainsKey(name))
                {
                    order.Add(name);
                }

                if (rest.EndsWith(" (fetch)", StringComparison.Ordinal))
                {
                    fetchUrls[name] = rest.Substring(0, rest.Length - " (fetch)".Length);
                }
                else if (rest.EndsWith(" (push)", StringComparison.Ordinal))
                {
                    pushUrls[name] = rest.Substring(0, rest.Length - " (push)".Length);
                }
            }

            var remotes = new List<Remote>(order.Count);
            foreach (var name in order)
            {
                fetchUrls.TryGetValue(name, out var fetchUrl);
                pushUrls.TryGetValue(name, out var pushUrl);
                remotes.Add(new Remote(name, fetchUrl ?? pushUrl ?? string.Empty, pushUrl ?? fetchUrl));
            }

            return remotes;
        }
    }
}
