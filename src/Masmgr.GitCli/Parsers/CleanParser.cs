using System;
using System.Collections.Generic;

namespace Masmgr.GitCli.Parsers
{
    internal static class CleanParser
    {
        private const string Removed = "Removing ";
        private const string Preview = "Would remove ";

        internal static IReadOnlyList<string> Parse(string output)
        {
            var lines = output.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            var paths = new List<string>(lines.Length);
            foreach (var line in lines)
            {
                if (line.StartsWith(Removed, StringComparison.Ordinal))
                {
                    paths.Add(line.Substring(Removed.Length));
                }
                else if (line.StartsWith(Preview, StringComparison.Ordinal))
                {
                    paths.Add(line.Substring(Preview.Length));
                }
            }

            return paths;
        }
    }
}
