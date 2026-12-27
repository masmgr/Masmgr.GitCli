using System;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    internal static class RepositorySnapshotReader
    {
        internal static async Task<RepositorySnapshot> GetSnapshotAsync(
            GitRepositoryContext context, StatusOptions? options, CancellationToken cancellationToken)
        {
            var statusQuery = new StatusQuery(options);

            // Keep one reader slot for the entire refresh, including bare and unborn HEAD.
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var locked = lease.Context;
            var (info, branchName) = await RepositoryInfoReader.ReadInfoAsync(lease, cancellationToken).ConfigureAwait(false);
            RepositoryStatus? status = null;
            Branch? head;
            if (info.IsBare)
            {
                head = await RepositoryInfoReader.ReadHeadAsync(lease, branchName, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                status = await statusQuery.ReadAsync(lease, info, cancellationToken).ConfigureAwait(false);
                head = RepositoryInfoReader.CreateHead(status.BranchName, status.HeadCommitId, status);
            }

            var signature = await new ConfigOperations(locked).BuildSignatureAsync(DateTimeOffset.Now, cancellationToken).ConfigureAwait(false);
            return new RepositorySnapshot(info, head, status, signature);
        }
    }
}
