using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Parses output of <c>git blame --line-porcelain</c>.
    /// </summary>
    public static class BlameParser
    {
        private const int OffsetComponentWidth = 2;
        private const int MinutesPerHour = 60;
        private const int MaxOffsetMinutes = 14 * MinutesPerHour;

        /// <summary>Parses <c>git blame --line-porcelain</c> output into <see cref="BlameLine"/> items.</summary>
        public static IReadOnlyList<BlameLine> Parse(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<BlameLine>();
            }

            var lines = output.Split(ParserPrimitives.LineFeedSeparator, StringSplitOptions.None);
            var results = new List<BlameLine>();
            var state = default(BlameEntryState);

            for (int i = 0; i < lines.Length; i++)
            {
                // Git separates lines with LF. Only a CR immediately before that LF belongs to CRLF.
                var rawLine = lines[i];
                if (i + 1 < lines.Length && rawLine.EndsWith("\r", StringComparison.Ordinal))
                {
                    rawLine = rawLine.Substring(0, rawLine.Length - 1);
                }

                if (rawLine.Length == 0)
                {
                    continue;
                }

                if (rawLine[0] == '\t')
                {
                    if (state.CommitId != null)
                    {
                        results.Add(state.ToBlameLine(rawLine.Substring(1)));
                    }

                    state = default;
                    continue;
                }

                if (state.CommitId == null)
                {
                    TryStartHeader(rawLine, ref state);
                }
                else
                {
                    ApplyMetadataLine(rawLine, ref state);
                }
            }

            return results;
        }

        // Only tab-prefixed source lines use the file encoding. Git metadata stays UTF-8.
        internal static string Decode(byte[] bytes, Encoding contentEncoding)
        {
            var text = new StringBuilder(bytes.Length);
            for (int start = 0; start < bytes.Length;)
            {
                var lf = Array.IndexOf(bytes, (byte)'\n', start);
                int end = lf < 0 ? bytes.Length : lf + 1;
                var encoding = bytes[start] == '\t' ? contentEncoding : Encoding.UTF8;
                text.Append(encoding.GetString(bytes, start, end - start));
                start = end;
            }
            return text.ToString();
        }

        private static void TryStartHeader(string line, ref BlameEntryState state)
        {
            var parts = line.Split(ParserPrimitives.SpaceSeparator, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || !ObjectId.TryParse(parts[0], out var commitId) || commitId == null)
            {
                return;
            }

            state.CommitId = commitId;
            state.OriginalLine = ParseInt(parts[1]);
            state.FinalLine = ParseInt(parts[2]);
        }

        private static void ApplyMetadataLine(string line, ref BlameEntryState state)
        {
            var spaceIdx = line.IndexOf(' ');
            if (spaceIdx <= 0)
            {
                return;
            }

            var key = line.Substring(0, spaceIdx);
            var val = line.Substring(spaceIdx + 1);

            switch (key)
            {
                case "author": state.AuthorName = val; break;
                case "author-mail": state.AuthorEmail = val.Trim().Trim('<', '>'); break;
                case "author-time": state.AuthorTime = ParseLong(val); break;
                case "author-tz": state.AuthorTz = val; break;
                case "committer": state.CommitterName = val; break;
                case "committer-mail": state.CommitterEmail = val.Trim().Trim('<', '>'); break;
                case "committer-time": state.CommitterTime = ParseLong(val); break;
                case "committer-tz": state.CommitterTz = val; break;
                case "summary": state.Summary = val; break;
                case "filename": state.FileName = val; break;
            }
        }

        private static DateTimeOffset FromUnixAndTz(long unixSeconds, string? tz)
        {
            if (unixSeconds < DateTimeOffset.MinValue.ToUnixTimeSeconds() ||
                unixSeconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            {
                return DateTimeOffset.MinValue;
            }

            var utc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            var offset = ParseTimezoneOffset(tz);
            var localTicks = utc.Ticks + offset.Ticks;
            return localTicks < 0 || localTicks > DateTime.MaxValue.Ticks ? utc : utc.ToOffset(offset);
        }

        private static TimeSpan ParseTimezoneOffset(string? tz)
        {
            if (string.IsNullOrEmpty(tz) || tz!.Length != 1 + 2 * OffsetComponentWidth || (tz[0] != '+' && tz[0] != '-'))
            {
                return TimeSpan.Zero;
            }

            var sign = tz[0] == '-' ? -1 : 1;
            if (int.TryParse(tz.Substring(1, OffsetComponentWidth), NumberStyles.None, CultureInfo.InvariantCulture, out var hours) &&
                int.TryParse(tz.Substring(1 + OffsetComponentWidth, OffsetComponentWidth), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) &&
                minutes < MinutesPerHour && hours * MinutesPerHour + minutes <= MaxOffsetMinutes)
            {
                return new TimeSpan(sign * hours, sign * minutes, 0);
            }

            return TimeSpan.Zero;
        }

        private static int ParseInt(string value) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

        private static long ParseLong(string value) =>
            long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

        private struct BlameEntryState
        {
            public ObjectId? CommitId;
            public int OriginalLine;
            public int FinalLine;
            public string? AuthorName;
            public string? AuthorEmail;
            public long AuthorTime;
            public string? AuthorTz;
            public string? CommitterName;
            public string? CommitterEmail;
            public long CommitterTime;
            public string? CommitterTz;
            public string? Summary;
            public string? FileName;

            public readonly BlameLine ToBlameLine(string content)
            {
                var author = new Signature(AuthorName ?? string.Empty, AuthorEmail ?? string.Empty, FromUnixAndTz(AuthorTime, AuthorTz));
                var committer = new Signature(CommitterName ?? string.Empty, CommitterEmail ?? string.Empty, FromUnixAndTz(CommitterTime, CommitterTz));
                return new BlameLine(
                    CommitId!,
                    OriginalLine,
                    FinalLine,
                    author,
                    committer,
                    Summary ?? string.Empty,
                    FileName ?? string.Empty,
                    content);
            }
        }
    }
}
