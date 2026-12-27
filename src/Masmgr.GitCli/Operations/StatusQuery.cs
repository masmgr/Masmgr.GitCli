using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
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

        internal static Task<GitCommandResult> ExecuteAsync(
            GitRepositoryContext.Lease lease, IReadOnlyList<string> args, CancellationToken cancellationToken) =>
            lease.Context.QueryAsync(args, environmentVariables: EnvironmentVariables, cancellationToken: cancellationToken);

        internal async Task<RepositoryStatus> ReadAsync(
            GitRepositoryContext.Lease lease, ResolvedHead? head, CancellationToken cancellationToken)
        {
            var result = await ExecuteAsync(lease, _args, cancellationToken).ConfigureAwait(false);
            var parsed = StatusPorcelainV2Parser.ParseRecords(result.StandardOutput, _includeUntracked);
            // A same-named tag can supply a misleading branch.oid for an unborn branch.
            if (head?.State == HeadState.Unborn)
            {
                parsed.HeadCommitId = null;
            }
            if (head == null && parsed.HasAmbiguousBranchName)
            {
                head = await RevisionResolver.ResolveSymbolicHeadAsync(lease.Context, cancellationToken).ConfigureAwait(false);
            }

            return head == null ? parsed.ToStatus() : parsed.ToStatus(head.LocalBranchName);
        }
    }
}
