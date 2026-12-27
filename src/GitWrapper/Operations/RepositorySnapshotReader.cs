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
            // Keep one reader slot for the entire refresh, including bare and unborn HEAD.
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var locked = lease.Context;
            var info = await RepositoryInfoReader.ReadInfoAsync(lease, cancellationToken).ConfigureAwait(false);
            RepositoryStatus? status = null;
            Branch? head;
            if (info.IsBare)
            {
                head = await RepositoryInfoReader.ReadHeadAsync(lease, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                status = await new IndexOperations(locked).RetrieveStatusAsync(options, cancellationToken).ConfigureAwait(false);
                var name = status.BranchName;
                head = new Branch(name ?? "(no branch)", name == null ? "HEAD" : "refs/heads/" + name,
                    status.HeadCommitId, false, true, status.UpstreamBranchName, status.AheadBy, status.BehindBy);
                info = new RepositoryInformation(info.Path, info.WorkingDirectory, false, name == null, status.HeadCommitId == null);
            }

            var signature = await new ConfigOperations(locked).BuildSignatureAsync(DateTimeOffset.Now, cancellationToken).ConfigureAwait(false);
            return new RepositorySnapshot(info, head, status, signature);
        }
    }
}
