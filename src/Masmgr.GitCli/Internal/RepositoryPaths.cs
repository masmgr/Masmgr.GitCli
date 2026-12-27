using System;
using System.IO;
using System.Linq;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Internal
{
    internal static class RepositoryPaths
    {
        private static readonly bool IsWindows = Path.DirectorySeparatorChar == '\\';
        private static readonly StringComparison FileSystemComparison = IsWindows
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private static bool IsGitMarker(string name) => string.Equals(name, ".git", FileSystemComparison);

        private static string WorktreeOrSelf(DirectoryInfo directory) =>
            IsGitMarker(directory.Name) && directory.Parent != null ? directory.Parent.FullName : directory.FullName;

        // Paths inside Git trees always use forward slashes, independent of the host OS.
        internal static string NormalizeTreePath(string? path, string paramName) =>
            Guard.FilePath(path?.Replace('\\', '/').TrimStart('/'), paramName);

        internal static string ResolveRelativePath(string baseDir, string path) =>
            Path.IsPathRooted(path) ? ResolveAbsolutePath(path) : Path.GetFullPath(Path.Combine(baseDir, path));

        internal static string ResolveAbsolutePath(string path)
        {
            if (!IsFullyQualified(path))
            {
                throw new InvalidDataException("Expected a fully qualified repository path.");
            }
            return Path.GetFullPath(path);
        }

        // Path.IsPathFullyQualified is unavailable on .NET Standard 2.0. On Windows
        // both C:folder and \folder depend on the calling process's current directory.
        private static bool IsFullyQualified(string path)
        {
            if (!IsWindows)
            {
                return Path.IsPathRooted(path);
            }

            return path.Length >= 3 &&
                ((IsSeparator(path[0]) && IsSeparator(path[1])) ||
                 (IsDriveLetter(path[0]) && path[1] == ':' && IsSeparator(path[2])));
        }

        private static bool IsSeparator(char value) => value is '/' or '\\';

        private static bool IsDriveLetter(char value) => value is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

        // Porcelain and ls-files report worktree-relative names even for ./ paths or absolute inputs.
        internal static string RelativeFilePath(string root, string path)
        {
            var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var fullPath = Path.GetFullPath(Path.Combine(prefix, path));
            if (fullPath.Length <= prefix.Length || !fullPath.StartsWith(prefix, FileSystemComparison))
            {
                throw new ArgumentException("Expected a file inside the worktree.", nameof(path));
            }
            return fullPath.Substring(prefix.Length).Replace(Path.DirectorySeparatorChar, '/').TrimEnd('/');
        }

        internal static bool IsFileAlias(string root, string path, string relativePath) =>
            File.Exists(Path.Combine(root, path)) && !HasExactSpelling(root, relativePath);

        // An insensitive filesystem can resolve a differently spelled parent, and Git can
        // echo that parent in an untracked path. Check names on disk one component at a time.
        internal static bool HasExactSpelling(string root, string relativePath)
        {
            var parent = root;
            foreach (var name in relativePath.Split(ParserPrimitives.SlashSeparator))
            {
                if (!Directory.EnumerateFileSystemEntries(parent, name)
                    .Any(entry => string.Equals(Path.GetFileName(entry), name, StringComparison.Ordinal)))
                {
                    return false;
                }
                parent = Path.Combine(parent, name);
            }
            return true;
        }

        internal static string? ReadGitFile(string root)
        {
            var marker = Path.Combine(root, ".git");
            if (!File.Exists(marker))
            {
                return null;
            }

            const string prefix = "gitdir: ";
            var reference = File.ReadAllText(marker).TrimEnd(ParserPrimitives.LineSeparators);
            return reference.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? ResolveRelativePath(root, reference.Substring(prefix.Length))
                : null;
        }

        // Main worktrees, their .git directories and linked worktrees share refs and objects.
        internal static string LockIdentity(string root, string? gitDirectory)
        {
            var full = Path.GetFullPath(root);
            // Use the same administrative directory as the pinned command.
            // Only discovery still needs to infer a location from the filesystem.
            var gitDir = gitDirectory ?? ReadGitFile(full);
            if (gitDir != null)
            {
                var common = Path.Combine(gitDir, "commondir");
                full = File.Exists(common)
                    ? ResolveRelativePath(gitDir, File.ReadAllText(common).TrimEnd(ParserPrimitives.LineSeparators))
                    : gitDir;
            }
            var key = WorktreeOrSelf(new DirectoryInfo(full));
            key = key.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return IsWindows ? key.ToUpperInvariant() : key;
        }

        internal static bool SameDirectory(string left, string right) =>
            string.Equals(left.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                right.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), FileSystemComparison);

        internal static string WorkingRoot(string path, string? discoveredGitDir = null)
        {
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            {
                var marker = Path.Combine(dir.FullName, ".git");
                // Git skips incomplete .git directories. Once discovery has run, only
                // accept the directory selected by Git, even if a nearer marker exists.
                if (File.Exists(marker) || (discoveredGitDir == null
                    ? File.Exists(Path.Combine(marker, "HEAD"))
                    : SameDirectory(marker, discoveredGitDir)))
                {
                    return dir.FullName;
                }

                if ((discoveredGitDir == null || SameDirectory(dir.FullName, discoveredGitDir)) &&
                    File.Exists(Path.Combine(dir.FullName, "HEAD")))
                {
                    if (File.Exists(Path.Combine(dir.FullName, "commondir")))
                    {
                        return LinkedRoot(dir.FullName);
                    }

                    if (Directory.Exists(Path.Combine(dir.FullName, "objects")) &&
                        Directory.Exists(Path.Combine(dir.FullName, "refs")))
                    {
                        return WorktreeOrSelf(dir);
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
                var marker = ResolveRelativePath(gitDir, File.ReadAllText(link).TrimEnd(ParserPrimitives.LineSeparators));
                if (IsGitMarker(Path.GetFileName(marker)))
                {
                    var root = Path.GetDirectoryName(marker)!;
                    var target = ReadGitFile(root);
                    if (target != null && SameDirectory(target, gitDir))
                    {
                        return root;
                    }
                }
            }

            throw new InvalidDataException("Cannot resolve the linked worktree's .git file.");
        }
    }
}
