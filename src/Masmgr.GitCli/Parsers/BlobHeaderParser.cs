using System;
using System.Globalization;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    // Strict success record for repository reads: <full object ID> SP blob SP <byte count>.
    // Missing and ambiguous records echo the caller's spec and are checked by the reader.
    internal static class BlobHeaderParser
    {
        private const string BlobMarker = " blob ";

        internal static bool TryParse(string header, ObjectId? expectedId, out long size)
        {
            size = 0;
            var width = header.IndexOf(BlobMarker, StringComparison.Ordinal);
            if (!ObjectId.IsValidLength(width) || !MatchesId(header, width, expectedId))
            {
                return false;
            }

            var digits = header.Substring(width + BlobMarker.Length);
            return digits.IndexOf('\0') < 0 &&
                long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out size);
        }

        private static bool MatchesId(string header, int width, ObjectId? expectedId)
        {
            if (expectedId != null)
            {
                return expectedId.Sha.Length == width && header.StartsWith(expectedId.Sha, StringComparison.Ordinal);
            }

            // ObjectId.TryParse tolerates surrounding whitespace in other Git formats.
            return ObjectId.TryParse(header.Substring(0, width), out var id) && id!.Sha.Length == width;
        }
    }
}
