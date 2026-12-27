using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Parses Git CLI <c>--progress</c> lines emitted on standard error (e.g. <c>Receiving objects: 42% (42/100)</c>).
    /// </summary>
    public static class GitProgressParser
    {
        private static readonly Regex ProgressRegex = new Regex(
            @"^(?<phase>[^:]+):\s*(?<pct>\d{1,3})%(?:\s*\((?<cur>\d+)/(?<tot>\d+)\))?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// Attempts to parse a single progress line from Git stderr into a <see cref="GitProgress"/>.
        /// </summary>
        public static bool TryParse(string? line, out GitProgress? progress)
        {
            progress = null;
            if (string.IsNullOrWhiteSpace(line))
            {
                return false;
            }

            var trimmed = line!.Trim();
            if (trimmed.StartsWith("remote:", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring("remote:".Length).TrimStart();
            }

            var match = ProgressRegex.Match(trimmed);
            if (!match.Success)
            {
                return false;
            }

            var phase = match.Groups["phase"].Value.Trim();
            var pct = int.TryParse(match.Groups["pct"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)
                ? (int?)p
                : null;
            var cur = match.Groups["cur"].Success &&
                      long.TryParse(match.Groups["cur"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c)
                ? (long?)c
                : null;
            var tot = match.Groups["tot"].Success &&
                      long.TryParse(match.Groups["tot"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var t)
                ? (long?)t
                : null;

            progress = new GitProgress(phase, pct, cur, tot, trimmed);
            return true;
        }
    }
}
