using System;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    internal readonly struct TrackingTarget(string local, string remote, string destination)
    {
        internal string Local { get; } = local;
        internal string Remote { get; } = remote;
        internal string Destination { get; } = destination;
    }

    internal static class TrackingTargetResolver
    {
        internal static async Task<TrackingTarget> ResolveAsync(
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
                return new TrackingTarget(target.Local, remoteName, target.Local);
            }
            if (target.Remote.Length == 0 || !target.Destination.StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("No upstream branch configured. Set tracking or specify a remote for the first push.");
            }
            return new TrackingTarget(target.Local, target.Remote, target.Destination);
        }
    }
}
