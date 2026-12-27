using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    internal static class RepositoryInfoReader
    {
        private static readonly string[] WorkTreeInfoArgs =
            { "rev-parse", "--git-dir", "--is-bare-repository", "--show-toplevel", "--symbolic-full-name", "--verify", "--quiet", "HEAD" };
        private static readonly string[] BareInfoArgs =
            { "rev-parse", "--git-dir", "--is-bare-repository", "--symbolic-full-name", "--verify", "--quiet", "HEAD" };

        internal static async Task<RepositoryInformation> GetInfoAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var metadata = await ReadInfoAsync(lease, cancellationToken).ConfigureAwait(false);
            return metadata.Info;
        }

        internal static async Task<Branch?> GetHeadAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var head = await RevisionResolver.ResolveSymbolicHeadAsync(lease.Context, cancellationToken).ConfigureAwait(false);
            return await ReadHeadAsync(lease, head, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<(RepositoryInformation Info, ResolvedHead Head)> ReadInfoAsync(
            GitRepositoryContext.Lease lease, CancellationToken cancellationToken)
        {
            var context = lease.Context;
            var args = context.HasWorkTree ? WorkTreeInfoArgs : BareInfoArgs;
            var result = await context.QueryAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            // This compound rev-parse writes repository metadata before it tries to resolve HEAD.
            // Accept exit 1 only with a valid metadata prefix and a confirmed unborn branch below.
            var missingHead = result.ExitedOneWithoutStderr;
            if (!result.IsSuccess && !missingHead)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            // Git can exit successfully without a symbolic name when another ref is named HEAD.
            var headOmitted = missingHead || GitDiagnostics.IsAmbiguousHead(result.StandardError);
            var parsed = RepositoryInfoParser.Parse(result.StandardOutput, headOmitted)
                ?? throw new InvalidDataException("Git returned invalid repository information.");
            var gitDir = RepositoryPaths.ResolveRelativePath(context.WorkingDirectory, parsed.GitDirectory);
            var workDir = parsed.WorkTree == null ? null : RepositoryPaths.ResolveAbsolutePath(parsed.WorkTree);

            var head = await RevisionResolver.ResolveHeadStateAsync(context, parsed.HeadReference, cancellationToken).ConfigureAwait(false);
            if (missingHead && head.State != HeadState.Unborn)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            var info = new RepositoryInformation(gitDir, workDir, parsed.IsBare,
                head.State == HeadState.Detached, head.State == HeadState.Unborn);
            return (info, head);
        }

        internal static async Task<Branch?> ReadHeadAsync(
            GitRepositoryContext.Lease lease, ResolvedHead head, CancellationToken cancellationToken)
        {
            var context = lease.Context;
            if (head.LocalBranchReference is string local)
            {
                return await new BranchOperations(context).GetAsync(local, cancellationToken).ConfigureAwait(false)
                    ?? CreateHead(head, null);
            }

            // Detached and non-local symbolic HEADs have no local branch metadata.
            var tip = await RevisionResolver.ResolveHeadTipAsync(context, cancellationToken).ConfigureAwait(false);
            return tip == null ? null : CreateHead(head, tip);
        }

        internal static Branch CreateHead(ResolvedHead head, ObjectId? tip, RepositoryStatus? status = null) =>
            new Branch(head.LocalBranchName ?? "(no branch)", head.LocalBranchReference ?? "HEAD",
                tip, isRemote: false, isCurrentRepositoryHead: true,
                status?.UpstreamBranchName, status?.AheadBy, status?.BehindBy);
    }
}
