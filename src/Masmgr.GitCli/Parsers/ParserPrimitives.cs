using System;
using System.Globalization;
using System.IO;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Shared separator arrays and parsing helpers used across Git CLI output parsers.
    /// </summary>
    internal static class ParserPrimitives
    {
        public static readonly char[] NullSeparator = { '\0' };
        public static readonly char[] LineSeparators = { '\r', '\n' };
        public static readonly char[] LineFeedSeparator = { '\n' };
        public static readonly char[] TabSeparator = { '\t' };
        public static readonly char[] SpaceSeparator = { ' ' };
        public static readonly char[] FieldSeparator = { '\x1f' };
        public static readonly char[] RecordSeparator = { '\x1e' };
        public static readonly char[] CommaSeparator = { ',' };
        public static readonly char[] SlashSeparator = { '/' };

        internal static ObjectId ParseObjectId(string output) =>
            ObjectId.TryParse(output, out var id) ? id! : throw new InvalidDataException("Git returned an invalid object ID.");

        // Git uses an all-zero ID for an absent side of a diff or an unborn HEAD.
        internal static ObjectId? NonZero(ObjectId id)
        {
            foreach (char digit in id.Sha)
            {
                if (digit != '0')
                {
                    return id;
                }
            }
            return null;
        }

        public static bool TryReadField(string text, ref int offset, out string field)
        {
            int end = text.IndexOf('\0', offset);
            field = end < 0 ? string.Empty : text.Substring(offset, end - offset);
            offset = end < 0 ? text.Length : end + 1;
            return end >= 0;
        }

        public static DateTimeOffset ParseIsoDateOrDefault(string value)
        {
            return DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var dto)
                ? dto
                : DateTimeOffset.MinValue;
        }
    }
}
