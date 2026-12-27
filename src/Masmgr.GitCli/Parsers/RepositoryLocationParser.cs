using System.IO;

namespace Masmgr.GitCli.Parsers
{
    internal static class RepositoryLocationParser
    {
        // --git-dir and --show-toplevel each return exactly one path when used alone.
        internal static string? ParsePath(string output)
        {
            using var lines = new StringReader(output);
            var path = lines.ReadLine();
            return IsPath(path) && lines.ReadLine() == null ? path : null;
        }

        internal static bool IsPath(string? path) =>
            !string.IsNullOrWhiteSpace(path) && path!.IndexOf('\0') < 0;

        // --show-cdup emits an empty line at the worktree root, a relative path
        // below it, an absolute path outside it, or no line inside a Git directory.
        internal static (string GitDirectory, bool IsBare, string? WorkTreePath)? Parse(string output)
        {
            using var lines = new StringReader(output);
            var header = ReadHeader(lines);
            var workTree = lines.ReadLine();
            if (header == null || (!string.IsNullOrEmpty(workTree) && !IsPath(workTree)) || lines.ReadLine() != null)
            {
                return null;
            }

            return (header.Value.GitDirectory, header.Value.IsBare, workTree);
        }

        // Both discovery and repository information start with --git-dir --is-bare-repository.
        internal static (string GitDirectory, bool IsBare)? ReadHeader(StringReader lines)
        {
            var directory = lines.ReadLine();
            var bare = lines.ReadLine();
            if (!IsPath(directory) || (bare != "true" && bare != "false"))
            {
                return null;
            }

            return (directory!, bare == "true");
        }
    }
}
