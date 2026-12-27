using System;
using System.IO;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    internal static class RevisionRangeParser
    {
        // A..B expands to B and ^A. A...B expands to B, A and zero or more excluded merge bases.
        internal static bool IsExpansion(string revision, string output)
        {
            int separator = revision.IndexOf("..", StringComparison.Ordinal);
            if (separator < 0)
            {
                return false;
            }

            using var lines = new StringReader(output);
            var first = lines.ReadLine();
            if (first == null || !ObjectId.TryParse(first, out var id) || id!.Sha.Length != first.Length)
            {
                return false;
            }

            var second = lines.ReadLine();
            bool symmetric = separator + 2 < revision.Length && revision[separator + 2] == '.';
            if (!symmetric)
            {
                return IsExclusion(second, first.Length) && lines.ReadLine() == null;
            }

            if (!IsId(second, first.Length))
            {
                return false;
            }
            while (lines.ReadLine() is string line)
            {
                if (!IsExclusion(line, first.Length))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsExclusion(string? line, int width) =>
            line != null && line.Length == width + 1 && line[0] == '^' && IsId(line.Substring(1), width);

        private static bool IsId(string? line, int width) =>
            line != null && line.Length == width && ObjectId.TryParse(line, out var id) && id!.Sha.Length == width;
    }
}
