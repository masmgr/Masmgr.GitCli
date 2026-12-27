using System.IO;

namespace GitWrapper.Parsers
{
    internal static class RepositoryLocationParser
    {
        // --show-cdup emits an empty line at the worktree root, a relative path
        // below it, an absolute path outside it, or no line inside a Git directory.
        internal static (string GitDirectory, bool IsBare, string? WorkTreePath)? Parse(string output)
        {
            using var lines = new StringReader(output);
            var header = ReadHeader(lines);
            var workTree = lines.ReadLine();
            if (header == null || workTree?.IndexOf('\0') >= 0 || lines.ReadLine() != null)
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
            if (string.IsNullOrWhiteSpace(directory) || directory!.IndexOf('\0') >= 0 || (bare != "true" && bare != "false"))
            {
                return null;
            }

            return (directory!, bare == "true");
        }
    }
}
