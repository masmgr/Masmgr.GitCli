using System;
using System.Collections.Generic;
using System.Globalization;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Parses output of: git count-objects -v
    /// </summary>
    public static class CountObjectsParser
    {
        /// <summary>
        /// Parses <c>git count-objects -v</c> output into an <see cref="ObjectStorageStats"/> instance.
        /// </summary>
        public static ObjectStorageStats Parse(string output)
        {
            var values = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(output))
            {
                var lines = output.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    var colon = line.IndexOf(':');
                    if (colon <= 0)
                    {
                        continue;
                    }

                    var key = line.Substring(0, colon).Trim();
                    var valStr = line.Substring(colon + 1).Trim();
                    if (long.TryParse(valStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    {
                        values[key] = parsed;
                    }
                }
            }

            return new ObjectStorageStats(
                GetOrZero(values, "count"),
                GetOrZero(values, "size"),
                GetOrZero(values, "in-pack"),
                GetOrZero(values, "packs"),
                GetOrZero(values, "size-pack"),
                GetOrZero(values, "prune-packable"),
                GetOrZero(values, "garbage"),
                GetOrZero(values, "size-garbage"));
        }

        private static long GetOrZero(Dictionary<string, long> values, string key)
        {
            return values.TryGetValue(key, out var val) ? val : 0;
        }
    }
}
