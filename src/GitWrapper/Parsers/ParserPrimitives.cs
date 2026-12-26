using System;
using System.Globalization;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Shared separator arrays and date parsing helpers used across Git CLI output parsers.
    /// </summary>
    internal static class ParserPrimitives
    {
        public static readonly char[] NullSeparator = { '\0' };
        public static readonly char[] LineSeparators = { '\r', '\n' };
        public static readonly char[] TabSeparator = { '\t' };
        public static readonly char[] SpaceSeparator = { ' ' };
        public static readonly char[] FieldSeparator = { '\x1f' };
        public static readonly char[] RecordSeparator = { '\x1e' };
        public static readonly char[] CommaSeparator = { ',' };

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
