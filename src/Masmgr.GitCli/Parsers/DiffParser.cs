using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Parses output of git diff (--name-status -z and --numstat -z).
    /// </summary>
    public static class DiffParser
    {
        private const int NumStatFieldCount = 3;
        private const int ModeWidth = 6;
        private const int SourceModeEnd = 1 + ModeWidth;
        private const int DestinationModeEnd = SourceModeEnd + 1 + ModeWidth;
        private const int SourceIdOffset = DestinationModeEnd + 1;

        /// <summary>Parses <c>git diff --name-status -z</c> output into <see cref="DiffEntry"/> items.</summary>
        public static IReadOnlyList<DiffEntry> ParseNameStatusZ(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<DiffEntry>();
            }

            var tokens = output.Split(ParserPrimitives.NullSeparator, StringSplitOptions.None);
            var entries = new List<DiffEntry>();

            for (var i = 0; i < tokens.Length; i++)
            {
                var statusToken = tokens[i];
                if (string.IsNullOrEmpty(statusToken))
                {
                    continue;
                }

                var code = statusToken[0];
                int? similarity = null;
                if (statusToken.Length > 1 &&
                    int.TryParse(statusToken.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sim))
                {
                    similarity = sim;
                }

                var kind = MapChangeKind(code);
                if (code == 'R' || code == 'C')
                {
                    if (i + 2 < tokens.Length)
                    {
                        var oldPath = tokens[++i];
                        var newPath = tokens[++i];
                        entries.Add(new DiffEntry(newPath, kind, oldPath, similarity));
                    }
                }
                else
                {
                    if (i + 1 < tokens.Length)
                    {
                        var path = tokens[++i];
                        entries.Add(new DiffEntry(path, kind));
                    }
                }
            }

            return entries;
        }

        /// <summary>Parses <c>git diff --numstat -z</c> output into <see cref="DiffEntry"/> items with line statistics.</summary>
        public static IReadOnlyList<DiffEntry> ParseNumStatZ(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<DiffEntry>();
            }

            var tokens = output.Split(ParserPrimitives.NullSeparator, StringSplitOptions.None);
            var entries = new List<DiffEntry>();

            for (var i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i];
                if (string.IsNullOrEmpty(token))
                {
                    continue;
                }

                var parts = token.Split(ParserPrimitives.TabSeparator, NumStatFieldCount);
                if (parts.Length < NumStatFieldCount)
                {
                    continue;
                }

                var isBinary = parts[0] == "-" && parts[1] == "-";
                var added = isBinary ? 0 : ParseInt(parts[0]);
                var deleted = isBinary ? 0 : ParseInt(parts[1]);

                string path;
                string? oldPath = null;
                var status = ChangeKind.Modified;

                if (string.IsNullOrEmpty(parts[2]))
                {
                    // Rename/copy format under -z: "<added>\t<deleted>\t\0<oldPath>\0<newPath>\0"
                    if (i + 2 < tokens.Length)
                    {
                        oldPath = tokens[++i];
                        path = tokens[++i];
                        status = ChangeKind.Renamed;
                    }
                    else
                    {
                        continue;
                    }
                }
                else
                {
                    path = parts[2];
                }

                entries.Add(new DiffEntry(path, status, oldPath, null, added, deleted, isBinary));
            }

            return entries;
        }

        /// <summary>Merges name-status entries with line statistics by path, matching repeated paths in occurrence order.</summary>
        public static IReadOnlyList<DiffEntry> Merge(
            IReadOnlyList<DiffEntry> nameStatusEntries,
            IReadOnlyList<DiffEntry> numStatEntries)
        {
            // Git normally emits both lists in the same order, including U and M
            // records for one conflicted file. Avoid allocating a queue for every path.
            if (nameStatusEntries.Select(e => e.Path).SequenceEqual(numStatEntries.Select(e => e.Path), StringComparer.Ordinal))
            {
                return nameStatusEntries.Zip(numStatEntries, WithStatistics).ToList();
            }

            // Callers can also provide differently ordered or incomplete lists.
            var statsByPath = new Dictionary<string, Queue<DiffEntry>>(StringComparer.Ordinal);
            foreach (var stat in numStatEntries)
            {
                if (!statsByPath.TryGetValue(stat.Path, out var queue))
                {
                    queue = new Queue<DiffEntry>();
                    statsByPath.Add(stat.Path, queue);
                }
                queue.Enqueue(stat);
            }

            var merged = new List<DiffEntry>(nameStatusEntries.Count);
            foreach (var entry in nameStatusEntries)
            {
                merged.Add(statsByPath.TryGetValue(entry.Path, out var queue) && queue.Count > 0
                    ? WithStatistics(entry, queue.Dequeue())
                    : entry);
            }

            return merged;
        }

        private static DiffEntry WithStatistics(DiffEntry entry, DiffEntry stat) =>
            new DiffEntry(entry.Path, entry.Status, entry.OldPath ?? stat.OldPath,
                entry.SimilarityPercentage, stat.LinesAdded, stat.LinesDeleted, stat.IsBinary);

        /// <summary>Parses NUL-delimited raw diffs with unabbreviated object IDs.</summary>
        public static IReadOnlyList<DiffEntry> ParseRawZ(string output)
        {
            var entries = new List<DiffEntry>();
            int offset = 0;
            while (ParserPrimitives.TryReadField(output, ref offset, out var header) &&
                   ParserPrimitives.TryReadField(output, ref offset, out var path))
            {
                // Two six-digit modes precede two equal-width IDs and the status token.
                int separator = header.IndexOf(' ', Math.Min(SourceIdOffset, header.Length));
                int width = separator - SourceIdOffset;
                int destinationIdOffset = separator + 1;
                int statusOffset = destinationIdOffset + width + 1;
                if (!ObjectId.IsValidLength(width) || header.Length <= statusOffset ||
                    header[0] != ':' || header[SourceModeEnd] != ' ' || header[DestinationModeEnd] != ' ' ||
                    header[statusOffset - 1] != ' ')
                {
                    break;
                }

                var status = MapChangeKind(header[statusOffset]);
                string? oldPath = null;
                int? score = null;
                if (status == ChangeKind.Renamed || status == ChangeKind.Copied)
                {
                    oldPath = path;
                    if (!ParserPrimitives.TryReadField(output, ref offset, out path))
                    {
                        break;
                    }
                    score = ParseInt(header.Substring(statusOffset + 1));
                }

                if (ObjectId.TryParse(header.Substring(SourceIdOffset, width), out var source) &&
                    ObjectId.TryParse(header.Substring(destinationIdOffset, width), out var destination))
                {
                    entries.Add(new DiffEntry(path, status, oldPath, score,
                        ParserPrimitives.NonZero(source!), ParserPrimitives.NonZero(destination!)));
                }
            }
            return entries;
        }

        private static ChangeKind MapChangeKind(char code)
        {
            switch (code)
            {
                case 'A': return ChangeKind.Added;
                case 'D': return ChangeKind.Deleted;
                case 'M': return ChangeKind.Modified;
                case 'R': return ChangeKind.Renamed;
                case 'C': return ChangeKind.Copied;
                case 'T': return ChangeKind.TypeChanged;
                case 'U': return ChangeKind.Conflicted;
                default: return ChangeKind.Unmodified;
            }
        }

        private static int ParseInt(string value)
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 0;
        }
    }
}
