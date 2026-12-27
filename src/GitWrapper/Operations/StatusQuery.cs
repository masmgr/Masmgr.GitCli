using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    // Validate and copy caller-supplied pathspecs before taking a repository lease.
    internal sealed class StatusQuery
    {
        private const string DirectoryPathMessage = "Expected a single file path.";

        // Keep both status forms from refreshing the index while sharing a read slot.
        private static readonly ReadOnlyDictionary<string, string?> EnvironmentVariables =
            new ReadOnlyDictionary<string, string?>(new Dictionary<string, string?> { ["GIT_OPTIONAL_LOCKS"] = "0" });

        private readonly List<string> _args = new List<string> { "status", "--porcelain=v2", "--branch", "-z" };
        private readonly bool _includeUntracked;

        internal StatusQuery(StatusOptions? options)
        {
            options ??= new StatusOptions();
            _includeUntracked = options.IncludeUntracked;
            _args.Add(_includeUntracked || options.IncludeIgnored ? "--untracked-files=all" : "--untracked-files=no");
            if (options.IncludeIgnored)
            {
                _args.Add("--ignored=matching");
            }

            if (options.PathSpec != null)
            {
                _args.Add("--");
                _args.AddRange(Guard.PathSpecs(options.PathSpec, nameof(options.PathSpec)));
            }
        }

        internal static async Task<FileStatus> ReadFileAsync(
            GitRepositoryContext.Lease lease, string path, CancellationToken cancellationToken)
        {
            var root = lease.Context.WorkingDirectory;
            var expected = RepositoryPaths.RelativeFilePath(root, path);
            var fullPath = Path.Combine(root, path);
            var isDirectory = Directory.Exists(fullPath);
            if (isDirectory && RepositoryPaths.HasExactSpelling(root, expected))
            {
                throw new ArgumentException(DirectoryPathMessage, nameof(path));
            }

            var args = new[] { "--literal-pathspecs", "status", "--porcelain=v2", "-z", "--untracked-files=all", "--ignored", "--", path };
            var result = await ExecuteAsync(lease, args, cancellationToken).ConfigureAwait(false);
            var entries = StatusPorcelainV2Parser.Parse(result.StandardOutput).Entries;
            // A directory that passed the check above has a different spelling on disk.
            // An index entry can still match the requested name exactly.
            var alias = isDirectory || (entries.Any(IsUntrackedOrIgnored) && File.Exists(fullPath) &&
                !RepositoryPaths.HasExactSpelling(root, expected));
            var state = GetFileState(expected, entries, alias);
            if (state.HasValue)
            {
                return state.Value;
            }

            var tracked = await lease.Context.QueryAsync(new[] { "--literal-pathspecs", "ls-files", "-z", "--", path },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var names = tracked.StandardOutput.Split(ParserPrimitives.NullSeparator, StringSplitOptions.RemoveEmptyEntries);
            var indexed = names.Select(name => new StatusEntry(name, FileStatus.Unaltered));
            return GetFileState(expected, indexed) ?? FileStatus.Nonexistent;
        }

        private static bool IsUntrackedOrIgnored(StatusEntry entry) =>
            entry.State is FileStatus.NewInWorkdir or FileStatus.Ignored;

        private static FileStatus? GetFileState(string path, IEnumerable<StatusEntry> entries, bool worktreeAlias = false)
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

        private static Task<GitCommandResult> ExecuteAsync(
            GitRepositoryContext.Lease lease, IReadOnlyList<string> args, CancellationToken cancellationToken) =>
            lease.Context.QueryAsync(args, environmentVariables: EnvironmentVariables, cancellationToken: cancellationToken);

        internal async Task<RepositoryStatus> ReadAsync(
            GitRepositoryContext.Lease lease, RepositoryInformation? info, CancellationToken cancellationToken)
        {
            var result = await ExecuteAsync(lease, _args, cancellationToken).ConfigureAwait(false);
            var parsed = StatusPorcelainV2Parser.ParseRecords(result.StandardOutput, _includeUntracked);
            // A same-named tag can supply a misleading branch.oid for an unborn branch.
            if (info?.IsHeadUnborn == true)
            {
                parsed.HeadCommitId = null;
            }
            var isHeadDetached = info?.IsHeadDetached;
            if (parsed.HasDetachedMarker && isHeadDetached == null)
            {
                isHeadDetached = await RevisionResolver.IsHeadDetachedAsync(lease.Context, cancellationToken).ConfigureAwait(false);
            }

            return parsed.ToStatus(isHeadDetached);
        }
    }
}
