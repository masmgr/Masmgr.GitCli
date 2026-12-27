using System;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal static class TrackingTargetResolver
    {
        internal static async Task<(string Local, string Remote, string Destination)> ResolveAsync(
            GitRepositoryContext.Lease lease, string? local, string? remoteName, CancellationToken cancellationToken)
        {
            const string fields = RemoteParser.TrackingFields;
            var format = local == null ? "%(if)%(HEAD)%(then)" + fields + "%(end)" : fields;
            var args = new[] { "for-each-ref", "--format=" + format, local ?? "refs/heads/" };
            var result = await lease.Context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            var target = RemoteParser.ParseTrackingTarget(result.StandardOutput, local)
                ?? throw new InvalidOperationException("A local branch with a commit is required. Check for detached or unborn HEAD.");
            if (remoteName != null)
            {
                return (target.Local, remoteName, target.Local);
            }
            if (target.Remote.Length == 0 || !target.Destination.StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("No upstream branch configured. Set tracking or specify a remote for the first push.");
            }
            return target;
        }
    }
}
