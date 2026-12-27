using System;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Operations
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
            var (info, resolvedHead) = await RepositoryInfoReader.ReadInfoAsync(lease, cancellationToken).ConfigureAwait(false);
            RepositoryStatus? status = null;
            Branch? head;
            if (info.IsBare)
            {
                head = await RepositoryInfoReader.ReadHeadAsync(lease, resolvedHead, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                status = await statusQuery.ReadAsync(lease, resolvedHead, cancellationToken).ConfigureAwait(false);
                head = RepositoryInfoReader.CreateHead(resolvedHead, status.HeadCommitId, status);
            }

            var signature = await new ConfigOperations(locked).BuildSignatureAsync(DateTimeOffset.Now, cancellationToken).ConfigureAwait(false);
            return new RepositorySnapshot(info, head, status, signature);
        }
    }
}
