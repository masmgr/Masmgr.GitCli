using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    internal static class FileStatusQuery
    {
        private const string DirectoryPathMessage = "Expected a single file path.";

        internal static async Task<FileStatus> ReadAsync(
            GitRepositoryContext.Lease lease, string path, CancellationToken cancellationToken)
        {
            var root = lease.Context.WorkingDirectory;
            var expected = RepositoryPaths.RelativeFilePath(root, path);
            var directoryAlias = CheckDirectoryAlias(root, path, expected);

            var args = new[] { "--literal-pathspecs", "status", "--porcelain=v2", "-z", "--untracked-files=all", "--ignored", "--", path };
            var result = await StatusQuery.ExecuteAsync(lease, args, cancellationToken).ConfigureAwait(false);
            var entries = StatusPorcelainV2Parser.Parse(result.StandardOutput).Entries;

            // Git can echo the requested spelling for worktree-only entries.
            // Index entries retain their own spelling and still count when a worktree path is an alias.
            var worktreeAlias = directoryAlias ||
                (entries.Any(IsUntrackedOrIgnored) && RepositoryPaths.IsFileAlias(root, path, expected));
            return MatchEntries(expected, entries, worktreeAlias)
                ?? await ReadIndexAsync(lease, path, expected, cancellationToken).ConfigureAwait(false);
        }

        private static bool CheckDirectoryAlias(string root, string path, string expected)
        {
            if (!Directory.Exists(Path.Combine(root, path)))
            {
                return false;
            }
            if (RepositoryPaths.HasExactSpelling(root, expected))
            {
                throw new ArgumentException(DirectoryPathMessage, nameof(path));
            }
            return true;
        }

        private static async Task<FileStatus> ReadIndexAsync(
            GitRepositoryContext.Lease lease, string path, string expected, CancellationToken cancellationToken)
        {
            var tracked = await lease.Context.QueryAsync(new[] { "--literal-pathspecs", "ls-files", "-z", "--", path },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var names = tracked.StandardOutput.Split(ParserPrimitives.NullSeparator, StringSplitOptions.RemoveEmptyEntries);
            var indexed = names.Select(name => new StatusEntry(name, FileStatus.Unaltered));
            return MatchEntries(expected, indexed) ?? FileStatus.Nonexistent;
        }

        private static bool IsUntrackedOrIgnored(StatusEntry entry) =>
            entry.State is FileStatus.NewInWorkdir or FileStatus.Ignored;

        // A null result means no matching entry. A clean index entry has a real value of zero.
        internal static FileStatus? MatchEntries(string path, IEnumerable<StatusEntry> entries, bool worktreeAlias = false)
        {
            var prefix = path + "/";
            FileStatus? state = null;
            var hasDescendants = false;
            foreach (var entry in entries)
            {
                var exact = string.Equals(entry.FilePath, path, StringComparison.Ordinal);
                if (!exact && !entry.FilePath.StartsWith(prefix, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Git returned an unrelated path for a single file.");
                }
                if (worktreeAlias && IsUntrackedOrIgnored(entry))
                {
                    continue;
                }

                if (exact)
                {
                    state = (state ?? FileStatus.Unaltered) | entry.State;
                }
                else
                {
                    hasDescendants = true;
                }
            }

            // A file can replace a deleted directory. Only its own flags count.
            if (!state.HasValue && hasDescendants)
            {
                throw new ArgumentException(DirectoryPathMessage, nameof(path));
            }
            return state;
        }
    }
}
