using System;
using System.Collections.Generic;
using System.Globalization;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Parses output of: git stash list --format=%gd%x1f%H%x1f%aI%x1f%gs -z
    /// </summary>
    public static class StashParser
    {
        private const int FieldCount = 4;

        /// <summary>The <c>git stash list --format</c> string expected by <see cref="Parse"/>.</summary>
        public const string FormatString = "%gd%x1f%H%x1f%aI%x1f%gs";

        /// <summary>Parses NUL-delimited <c>git stash list</c> output formatted with <see cref="FormatString"/>.</summary>
        public static IReadOnlyList<Stash> Parse(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<Stash>();
            }

            var records = output.Split(ParserPrimitives.NullSeparator, StringSplitOptions.RemoveEmptyEntries);
            var stashes = new List<Stash>(records.Length);

            foreach (var rawRecord in records)
            {
                var record = rawRecord.TrimStart('\r', '\n');
                if (string.IsNullOrEmpty(record))
                {
                    continue;
                }

                var fields = record.Split(ParserPrimitives.FieldSeparator, FieldCount);
                if (fields.Length < FieldCount)
                {
                    continue;
                }

                if (!ObjectId.TryParse(fields[1], out var id) || id == null)
                {
                    continue;
                }

                var index = ParseStashIndex(fields[0], stashes.Count);
                var date = ParserPrimitives.ParseIsoDateOrDefault(fields[2]);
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
