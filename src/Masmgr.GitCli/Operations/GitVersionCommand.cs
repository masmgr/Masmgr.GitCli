using System;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Operations
{
    internal static class GitVersionCommand
    {
        internal static readonly string[] Arguments = { "--version" };

        internal static Version ReadVersion(GitCommandResult result)
        {
            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, Arguments);
            }

            return ParseVersion(result.StandardOutput) ?? throw new FormatException("Unrecognized Git version.");
        }

        internal static Version? ParseVersion(string output)
        {
            const string prefix = "git version ";
            if (!output.StartsWith(prefix, StringComparison.Ordinal))
            {
                return null;
            }
            int end = prefix.Length;
            int dots = 0;
            while (end < output.Length)
            {
                char c = output[end];
                if (c == '.' && dots < 2)
                {
                    dots++;
                }
                else if (c < '0' || c > '9')
                {
                    break;
                }
                end++;
            }
            return Version.TryParse(output.Substring(prefix.Length, end - prefix.Length), out var version) ? version : null;
        }
    }
}
