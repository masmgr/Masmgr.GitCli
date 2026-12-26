using System;
using System.Collections.Generic;
using System.Globalization;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses output of: git stash list --format=%gd%x1f%H%x1f%aI%x1f%gs -z
    /// </summary>
    public static class StashParser
    {
        public const string FormatString = "%gd%x1f%H%x1f%aI%x1f%gs";

        private static readonly char[] NullSeparator = { '\0' };
        private static readonly char[] FieldSeparator = { '\x1f' };

        public static IReadOnlyList<Stash> Parse(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<Stash>();
            }

            var records = output.Split(NullSeparator, StringSplitOptions.RemoveEmptyEntries);
            var stashes = new List<Stash>(records.Length);

            foreach (var rawRecord in records)
            {
                var record = rawRecord.TrimStart('\r', '\n');
                if (string.IsNullOrEmpty(record))
                {
                    continue;
                }

                var fields = record.Split(FieldSeparator, StringSplitOptions.None);
                if (fields.Length < 4)
                {
                    continue;
                }

                if (!ObjectId.TryParse(fields[1], out var id) || id == null)
                {
                    continue;
                }

                var index = ParseStashIndex(fields[0], stashes.Count);
                DateTimeOffset.TryParse(fields[2], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date);
                var message = fields[3].TrimEnd('\r', '\n');

                stashes.Add(new Stash(index, id, message, date));
            }

            return stashes;
        }

        private static int ParseStashIndex(string reflogSelector, int fallback)
        {
            var open = reflogSelector.IndexOf('{');
            var close = reflogSelector.IndexOf('}');
            if (open >= 0 && close > open)
            {
                var numStr = reflogSelector.Substring(open + 1, close - open - 1);
                if (int.TryParse(numStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    return parsed;
                }
            }

            return fallback;
        }
    }
}
