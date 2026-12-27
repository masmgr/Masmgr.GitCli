using System;
using System.IO;

namespace GitWrapper.Parsers
{
    internal static class RepositoryInfoParser
    {
        // --symbolic-full-name --verify --quiet HEAD omits the third line on an unborn branch.
        // The caller confirms that state before accepting a two-line response.
        internal static (string GitDirectory, bool IsBare, bool IsHeadDetached)? Parse(string output, bool isHeadUnborn)
        {
            using var lines = new StringReader(output);
            var header = RepositoryLocationParser.ReadHeader(lines);
            var head = lines.ReadLine();
            if (header == null || lines.ReadLine() != null)
            {
                return null;
            }

            if (isHeadUnborn ? head != null : !IsHeadReference(head))
            {
                return null;
            }

            return (header.Value.GitDirectory, header.Value.IsBare, head == "HEAD");
        }

        private static bool IsHeadReference(string? head) =>
            head == "HEAD" || (head != null && head.StartsWith("refs/", StringComparison.Ordinal) &&
                head.Length > "refs/".Length && head.IndexOf('\0') < 0);

        internal static string? ParseWorkTree(string output)
        {
            using var lines = new StringReader(output);
            var path = lines.ReadLine();
            return !string.IsNullOrWhiteSpace(path) && path!.IndexOf('\0') < 0 && lines.ReadLine() == null
                ? path
                : null;
        }
    }
}
