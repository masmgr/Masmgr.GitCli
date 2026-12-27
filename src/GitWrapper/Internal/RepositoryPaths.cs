using System;
using System.IO;
using GitWrapper.Parsers;

namespace GitWrapper.Internal
{
    internal static class RepositoryPaths
    {
        internal static bool SameDirectory(string left, string right) =>
            string.Equals(left.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                right.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        internal static string WorkingRoot(string path)
        {
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            {
                var marker = Path.Combine(dir.FullName, ".git");
                if (Directory.Exists(marker) || File.Exists(marker))
                {
                    return dir.FullName;
                }

                if (File.Exists(Path.Combine(dir.FullName, "HEAD")))
                {
                    if (File.Exists(Path.Combine(dir.FullName, "commondir")))
                    {
                        return LinkedRoot(dir.FullName);
                    }

                    if (Directory.Exists(Path.Combine(dir.FullName, "objects")) &&
                        Directory.Exists(Path.Combine(dir.FullName, "refs")))
                    {
                        return dir.Name == ".git" && dir.Parent != null ? dir.Parent.FullName : dir.FullName;
                    }
                }
            }

            return path;
        }

        private static string LinkedRoot(string gitDir)
        {
            var link = Path.Combine(gitDir, "gitdir");
            if (File.Exists(link))
            {
                var marker = Path.GetFullPath(Path.Combine(gitDir, File.ReadAllText(link).TrimEnd(ParserPrimitives.LineSeparators)));
                if (Path.GetFileName(marker) == ".git" && File.Exists(marker))
                {
                    var root = Path.GetDirectoryName(marker)!;
                    var reference = File.ReadAllText(marker).TrimEnd(ParserPrimitives.LineSeparators);
                    const string prefix = "gitdir: ";
                    if (reference.StartsWith(prefix, StringComparison.Ordinal) &&
                        SameDirectory(Path.GetFullPath(Path.Combine(root, reference.Substring(prefix.Length))), gitDir))
                    {
                        return root;
                    }
                }
            }

            throw new InvalidDataException("Cannot resolve the linked worktree's .git file.");
        }
    }
}
