using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    // Validate and copy caller-supplied pathspecs before taking a repository lease.
    internal sealed class StatusQuery
    {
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

            if (options.PathSpec != null && options.PathSpec.Count > 0)
            {
                _args.Add("--");
                _args.AddRange(Guard.Paths(options.PathSpec, nameof(options.PathSpec)));
            }
        }

        internal async Task<RepositoryStatus> ReadAsync(
            GitRepositoryContext.Lease lease, bool? isHeadDetached, CancellationToken cancellationToken)
        {
            var result = await lease.Context.QueryAsync(_args, cancellationToken: cancellationToken).ConfigureAwait(false);
            var parsed = StatusPorcelainV2Parser.ParseRecords(result.StandardOutput, _includeUntracked);
            if (parsed.HasDetachedMarker && isHeadDetached == null)
            {
                var branch = await RevisionResolver.GetCurrentBranchNameAsync(lease.Context, cancellationToken).ConfigureAwait(false);
                isHeadDetached = branch == null;
            }

            return parsed.ToStatus(isHeadDetached);
        }
    }
}
