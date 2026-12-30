using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Masmgr.GitCli.Execution
{
    /// <summary>
    /// Masks embedded credentials in URLs (e.g. https://user:token@host/repo.git) before including
    /// command strings in exception messages or logs.
    /// </summary>
    internal static class GitCommandSanitizer
    {
        private static readonly Regex EmbeddedCredentialsRegex = new Regex(
            @"(?<scheme>[a-zA-Z][a-zA-Z0-9+\-.]*://)(?<creds>[^/\s]+)@",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // An argument can contain multiple header lines. In "config --null" output
        // LF separates the key from its value and only NUL ends the record.
        private static readonly Regex ExtraHeader = new Regex(
            @"(http\.(?:extraheader|[^\s\0]+?\.extraheader)(?:[ \t]*=|[ \t]+|\r?\n))[^\0]*",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string FormatCommandForDisplay(IReadOnlyList<string> arguments)
        {
            if (arguments == null || arguments.Count == 0)
            {
                return "git";
            }

            var sanitized = new string[arguments.Count];
            for (var i = 0; i < arguments.Count; i++)
            {
                sanitized[i] = i > 0 && arguments[i - 1].StartsWith("http.", StringComparison.OrdinalIgnoreCase)
                    && arguments[i - 1].EndsWith(".extraheader", StringComparison.OrdinalIgnoreCase)
                    ? "***" : SanitizeText(arguments[i]);
            }

            return "git " + string.Join(" ", sanitized);
        }

        public static string SanitizeText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return EmbeddedCredentialsRegex.Replace(ExtraHeader.Replace(text, "$1***"), "${scheme}***@");
        }
    }
}
