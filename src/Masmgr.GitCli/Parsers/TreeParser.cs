using System;
using System.Collections.Generic;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    internal static class TreeParser
    {
        // ls-tree -z: <mode> SP <type> SP <id> TAB <path> NUL
        internal static Dictionary<string, ObjectId> ParseBlobs(string output)
        {
            var blobs = new Dictionary<string, ObjectId>(StringComparer.Ordinal);
            int offset = 0;
            while (ParserPrimitives.TryReadField(output, ref offset, out var record))
            {
                int tab = record.IndexOf('\t');
                if (tab <= 0)
                {
                    continue;
                }
                var fields = record.Substring(0, tab).Split(ParserPrimitives.SpaceSeparator);
                if (fields.Length == 3 && fields[1] == "blob" &&
                    ObjectId.TryParse(fields[2], out var id) && id != null)
                {
                    blobs[record.Substring(tab + 1)] = id;
                }
            }
            return blobs;
        }
    }
}
