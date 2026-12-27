using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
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
            var name = await RevisionResolver.GetCurrentBranchNameAsync(lease.Context, cancellationToken).ConfigureAwait(false);
            return await ReadHeadAsync(lease, name, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<(RepositoryInformation Info, string? BranchName)> ReadInfoAsync(
            GitRepositoryContext.Lease lease, CancellationToken cancellationToken)
        {
            var context = lease.Context;
            var args = context.HasWorkTree ? WorkTreeInfoArgs : BareInfoArgs;
            var result = await context.QueryAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess && !result.IsQuietMiss)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            // Git can exit successfully without a symbolic name when another ref is named HEAD.
            var headOmitted = !result.IsSuccess || GitDiagnostics.IsAmbiguousHead(result.StandardError);
            var parsed = RepositoryInfoParser.Parse(result.StandardOutput, headOmitted)
                ?? throw new InvalidDataException("Git returned invalid repository information.");
            var gitDir = RepositoryPaths.ResolveRelativePath(context.WorkingDirectory, parsed.GitDirectory);
            var workDir = parsed.WorkTree == null ? null : RepositoryPaths.ResolveAbsolutePath(parsed.WorkTree);

            var head = await RevisionResolver.ResolveHeadStateAsync(context, parsed.HeadReference, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess && head.State != HeadState.Unborn)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            var info = new RepositoryInformation(gitDir, workDir, parsed.IsBare,
                head.State == HeadState.Detached, head.State == HeadState.Unborn);
            return (info, head.BranchName);
        }

        internal static async Task<Branch?> ReadHeadAsync(
            GitRepositoryContext.Lease lease, string? name, CancellationToken cancellationToken)
        {
            var context = lease.Context;
            if (name != null)
            {
                var canonical = "refs/heads/" + name;
                return await new BranchOperations(context).GetAsync(canonical, cancellationToken).ConfigureAwait(false)
                    ?? CreateHead(name, null);
            }

            // Detached HEAD fallback
            var headCommit = await RevisionResolver.ResolveHeadTipAsync(context, cancellationToken).ConfigureAwait(false);
            return headCommit == null ? null : CreateHead(null, headCommit);
        }

        internal static Branch CreateHead(string? name, ObjectId? tip, RepositoryStatus? status = null) =>
            new Branch(name ?? "(no branch)", name == null ? "HEAD" : "refs/heads/" + name,
                tip, isRemote: false, isCurrentRepositoryHead: true,
                status?.UpstreamBranchName, status?.AheadBy, status?.BehindBy);
    }
}
