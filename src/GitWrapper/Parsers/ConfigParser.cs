using System;
using System.Collections.Generic;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses output of: git config --list --null
    /// </summary>
    public static class ConfigParser
    {
        private static readonly char[] NullSeparator = { '\0' };

        public static IReadOnlyList<ConfigurationEntry> ParseNullDelimited(
            string output,
            ConfigurationLevel? level = null)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<ConfigurationEntry>();
            }

            var records = output.Split(NullSeparator, StringSplitOptions.RemoveEmptyEntries);
            var entries = new List<ConfigurationEntry>(records.Length);

            foreach (var record in records)
            {
                var newlineIndex = record.IndexOf('\n');
                if (newlineIndex < 0)
                {
                    entries.Add(new ConfigurationEntry(record, string.Empty, level));
                }
                else
                {
                    var key = record.Substring(0, newlineIndex);
                    var value = record.Substring(newlineIndex + 1);
                    entries.Add(new ConfigurationEntry(key, value, level));
                }
            }

            return entries;
        }
    }
}
