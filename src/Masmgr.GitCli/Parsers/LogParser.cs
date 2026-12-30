using System;
using System.Collections.Generic;
using System.IO;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Parses output of git log using unit-separator delimited fields and NUL-delimited records.
    /// </summary>
    public static class LogParser
    {
        internal const int CommitFieldCount = 10;

        /// <summary>The <c>git log --format</c> string expected by <see cref="Parse"/>.</summary>
        public const string FormatString = "%H%x1f%P%x1f%an%x1f%ae%x1f%aI%x1f%cn%x1f%ce%x1f%cI%x1f%s%x1f%B";

        internal const string SummaryFormat = "%H%x00%s%x00%an%x00%aI";

        internal static IReadOnlyList<CommitSummary> ParseSummaries(string output)
        {
            var summaries = new List<CommitSummary>();
            int offset = 0;
            while (offset < output.Length)
            {
                var sha = ReadField(output, ref offset);
                var subject = ReadField(output, ref offset);
                var author = ReadField(output, ref offset);
                var date = ReadField(output, ref offset);
                if (!ObjectId.TryParse(sha, out var id))
                {
                    throw new InvalidDataException("Invalid commit summary ID.");
                }

                summaries.Add(new CommitSummary(id!, subject, author, ParserPrimitives.ParseIsoDateOrDefault(date)));
            }
            return summaries;
        }

        internal const string WireFormat = "%H%x00%P%x00%an%x00%ae%x00%aI%x00%cn%x00%ce%x00%cI%x00%s%x00%B";

        internal static IReadOnlyList<Commit> ParseWire(string output)
        {
            var fields = new string[CommitFieldCount];
            var commits = new List<Commit>();
            int offset = 0;
            while (offset < output.Length)
            {
                ReadWireFields(output, ref offset, fields);
                commits.Add(ParseWireCommit(fields));
            }

            return commits;
        }

        internal static Commit ParseSingle(string output, ObjectId expectedId)
        {
            var fields = new string[CommitFieldCount];
            int offset = 0;
            ReadWireFields(output, ref offset, fields);
            // Check framing before parsing.
            if (offset != output.Length)
            {
                throw new InvalidDataException("Expected exactly one git log record.");
            }
            var commit = ParseFields(fields);
            if (commit == null || commit.Id != expectedId || fields[0].Length != expectedId.Sha.Length)
            {
                throw new InvalidDataException("Git returned an unexpected commit ID.");
            }
            return commit;
        }

        private static void ReadWireFields(string output, ref int offset, string[] fields)
        {
            for (int i = 0; i < fields.Length; i++)
            {
                fields[i] = ReadField(output, ref offset);
            }
        }

        // With -z every field has a terminator, even an empty final message.
        // A missing field and an unterminated field are both incomplete records.
        private static string ReadField(string output, ref int offset) =>
            ParserPrimitives.TryReadField(output, ref offset, out var field) ? field : throw TruncatedRecord();

        internal static InvalidDataException TruncatedRecord() => new InvalidDataException("Truncated git log record.");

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

            return ParseFields(trimmedRecord.Split(ParserPrimitives.FieldSeparator, CommitFieldCount));
        }

        internal static Commit ParseWireCommit(string[] fields) =>
            ParseFields(fields) ?? throw new InvalidDataException("Invalid git log record.");

        private static Commit? ParseFields(string[] fields)
        {
            if (fields.Length < CommitFieldCount)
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
            var fullMessage = fields[9];

            return new Commit(id, parents, author, committer, subject, fullMessage);
        }
    }
}
