using System;
using System.Collections.Generic;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Parses output of: git config --list --null
    /// </summary>
    public static class ConfigParser
    {
        /// <summary>
        /// Parses NUL-delimited <c>git config --list --null</c> output into <see cref="ConfigurationEntry"/> items.
        /// </summary>
        public static IReadOnlyList<ConfigurationEntry> ParseNullDelimited(
            string output,
            ConfigurationLevel? level = null)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<ConfigurationEntry>();
            }

            var records = output.Split(ParserPrimitives.NullSeparator, StringSplitOptions.RemoveEmptyEntries);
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
