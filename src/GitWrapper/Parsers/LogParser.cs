using System;
using System.Collections.Generic;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses output of git log using unit-separator delimited fields and NUL-delimited records.
    /// </summary>
    public static class LogParser
    {
        /// <summary>The <c>git log --format</c> string expected by <see cref="Parse"/>.</summary>
        public const string FormatString = "%H%x1f%P%x1f%an%x1f%ae%x1f%aI%x1f%cn%x1f%ce%x1f%cI%x1f%s%x1f%B";

        /// <summary>Parses NUL-delimited <c>git log</c> output formatted with <see cref="FormatString"/>.</summary>
        public static IReadOnlyList<Commit> Parse(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<Commit>();
            }

            var records = output.Split(ParserPrimitives.NullSeparator, StringSplitOptions.RemoveEmptyEntries);
            var commits = new List<Commit>(records.Length);

            foreach (var record in records)
            {
                var commit = ParseRecord(record);
                if (commit != null)
                {
                    commits.Add(commit);
                }
            }

            return commits;
        }

        /// <summary>Parses a single unit-separator delimited commit record formatted with <see cref="FormatString"/>.</summary>
        public static Commit? ParseRecord(string record)
        {
            if (string.IsNullOrEmpty(record))
            {
                return null;
            }

            var trimmedRecord = record.TrimStart('\r', '\n');
            if (string.IsNullOrEmpty(trimmedRecord))
            {
                return null;
            }

            var fields = trimmedRecord.Split(ParserPrimitives.FieldSeparator, StringSplitOptions.None);
            if (fields.Length < 10)
            {
                return null;
            }

            if (!ObjectId.TryParse(fields[0], out var id) || id == null)
            {
                return null;
            }

            var parents = new List<ObjectId>();
            if (!string.IsNullOrWhiteSpace(fields[1]))
            {
                var parentShas = fields[1].Split(ParserPrimitives.SpaceSeparator, StringSplitOptions.RemoveEmptyEntries);
                foreach (var sha in parentShas)
                {
                    if (ObjectId.TryParse(sha, out var parentId) && parentId != null)
                    {
                        parents.Add(parentId);
                    }
                }
            }

            var author = new Signature(fields[2], fields[3], ParserPrimitives.ParseIsoDateOrDefault(fields[4]));
            var committer = new Signature(fields[5], fields[6], ParserPrimitives.ParseIsoDateOrDefault(fields[7]));
            var subject = fields[8];
            var fullMessage = fields[9].TrimEnd('\r', '\n');

            return new Commit(id, parents, author, committer, subject, fullMessage);
        }
    }
}
