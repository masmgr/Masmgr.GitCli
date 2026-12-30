using System;
using System.Collections.Generic;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Parses remote URLs, advertised refs and branch tracking information.
    /// </summary>
    public static class RemoteParser
    {
        internal const string TrackingFields = "%(refname)%09%(upstream:remotename)%09%(upstream:remoteref)";

        internal static (string Local, string Remote, string Destination)? ParseTrackingTarget(
            string output, string? local)
        {
            foreach (var row in output.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = row.Split(ParserPrimitives.TabSeparator);
                if (parts.Length != 3 || (local != null && parts[0] != local))
                {
                    continue;
                }

                return (parts[0], parts[1], parts[2]);
            }

            return null;
        }

        internal static IReadOnlyDictionary<string, ObjectId> ParseReferences(string output)
        {
            var refs = new Dictionary<string, ObjectId>(StringComparer.Ordinal);
            var lines = output.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var tabIndex = line.IndexOf('\t');
                if (tabIndex <= 0)
                {
                    continue;
                }

                var sha = line.Substring(0, tabIndex).Trim();
                var refName = line.Substring(tabIndex + 1);
                if (ObjectId.TryParse(sha, out var id) && id != null)
                {
                    refs[refName] = id;
                }
            }

            return refs;
        }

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

                var filter = rest.LastIndexOf(" (fetch) [", StringComparison.Ordinal);
                if (filter >= 0 && rest.EndsWith("]", StringComparison.Ordinal))
                {
                    fetchUrls[name] = rest.Substring(0, filter);
                }
                else if (rest.EndsWith(" (fetch)", StringComparison.Ordinal))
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
