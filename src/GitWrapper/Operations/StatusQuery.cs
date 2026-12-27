using System.Collections.Generic;
using System.Collections.ObjectModel;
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
            var args = new[] { "--literal-pathspecs", "status", "--porcelain=v2", "-z", "--untracked-files=all", "--ignored", "--", path };
            var result = await ExecuteAsync(lease, args, cancellationToken).ConfigureAwait(false);
            var entries = StatusPorcelainV2Parser.Parse(result.StandardOutput).Entries;
            if (entries.Count != 0)
            {
                return entries.Aggregate(FileStatus.Unaltered, (state, entry) => state | entry.State);
            }

            var tracked = await lease.Context.QueryAsync(new[] { "--literal-pathspecs", "ls-files", "-z", "--", path },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return tracked.StandardOutput.Length == 0 ? FileStatus.Nonexistent : FileStatus.Unaltered;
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
