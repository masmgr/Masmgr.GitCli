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
            var directory = lines.ReadLine();
            var bare = lines.ReadLine();
            var workTree = lines.ReadLine();
            if (string.IsNullOrEmpty(directory) || (bare != "true" && bare != "false") || lines.ReadLine() != null)
            {
                return null;
            }

            return (directory!, bare == "true", workTree);
        }
    }
}
