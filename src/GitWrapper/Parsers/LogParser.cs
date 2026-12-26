using System;
using System.Collections.Generic;
using System.Globalization;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses output of git log using unit-separator delimited fields and NUL-delimited records.
    /// </summary>
    public static class LogParser
    {
        public const string FormatString = "%H%x1f%P%x1f%an%x1f%ae%x1f%aI%x1f%cn%x1f%ce%x1f%cI%x1f%s%x1f%B";

        private static readonly char[] NullSeparator = { '\0' };
        private static readonly char[] FieldSeparator = { '\x1f' };
        private static readonly char[] SpaceSeparator = { ' ' };

        public static IReadOnlyList<Commit> Parse(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<Commit>();
            }

            var records = output.Split(NullSeparator, StringSplitOptions.RemoveEmptyEntries);
            var commits = new List<Commit>(records.Length);

            foreach (var record in records)
            {
                var trimmedRecord = record.TrimStart('\r', '\n');
                if (string.IsNullOrEmpty(trimmedRecord))
                {
                    continue;
                }

                var fields = trimmedRecord.Split(FieldSeparator, StringSplitOptions.None);
                if (fields.Length < 10)
                {
                    continue;
                }

                if (!ObjectId.TryParse(fields[0], out var id) || id == null)
                {
                    continue;
                }

                var parents = new List<ObjectId>();
                if (!string.IsNullOrWhiteSpace(fields[1]))
                {
                    var parentShas = fields[1].Split(SpaceSeparator, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var sha in parentShas)
                    {
                        if (ObjectId.TryParse(sha, out var parentId) && parentId != null)
                        {
                            parents.Add(parentId);
                        }
                    }
                }

                var authorDate = ParseDate(fields[4]);
                var author = new Signature(fields[2], fields[3], authorDate);

                var committerDate = ParseDate(fields[7]);
                var committer = new Signature(fields[5], fields[6], committerDate);

                var subject = fields[8];
                var fullMessage = fields[9].TrimEnd('\r', '\n');

                commits.Add(new Commit(id, parents, author, committer, subject, fullMessage));
            }

            return commits;
        }

        private static DateTimeOffset ParseDate(string value)
        {
            if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            {
                return dto;
            }

            return DateTimeOffset.MinValue;
        }
    }
}
