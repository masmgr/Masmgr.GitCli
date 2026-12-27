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
        private static readonly string[] RevParseTopLevelArgs = { "rev-parse", "--show-toplevel" };
        private static readonly string[] HeadInfoArgs = { "rev-parse", "--git-dir", "--is-bare-repository", "--symbolic-full-name", "--verify", "--quiet", "HEAD" };

        internal static async Task<RepositoryInformation> GetInfoAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            return await ReadInfoAsync(lease, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<Branch?> GetHeadAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            return await ReadHeadAsync(lease, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<RepositoryInformation> ReadInfoAsync(GitRepositoryContext.Lease lease, CancellationToken cancellationToken)
        {
            var context = lease.Context;
            var infoRes = await context.QueryAsync(
                HeadInfoArgs, throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!infoRes.IsSuccess && (!infoRes.IsQuietMiss ||
                !await RevisionResolver.IsUnbornHeadAsync(context, cancellationToken).ConfigureAwait(false)))
            {
                throw GitRepositoryContext.CreateClassifiedException(infoRes, HeadInfoArgs);
            }

            // Git can exit successfully without a symbolic name when another ref is named HEAD.
            var headOmitted = !infoRes.IsSuccess || GitDiagnostics.IsAmbiguousHead(infoRes.StandardError);
            var parsed = RepositoryInfoParser.Parse(infoRes.StandardOutput, headOmitted)
                ?? throw new InvalidDataException("Git returned invalid repository information.");
            var gitDir = RepositoryPaths.ResolveRelativePath(context.WorkingDirectory, parsed.GitDirectory);
            var state = infoRes.IsSuccess
                ? await RevisionResolver.ResolveHeadStateAsync(context, parsed.HeadReference, cancellationToken).ConfigureAwait(false)
                : HeadState.Unborn;
            var workDir = parsed.IsBare ? null : await ReadWorkTreeAsync(context, cancellationToken).ConfigureAwait(false);
            return new RepositoryInformation(gitDir, workDir, parsed.IsBare, state == HeadState.Detached, state == HeadState.Unborn);
        }

        private static async Task<string> ReadWorkTreeAsync(GitRepositoryContext context, CancellationToken token)
        {
            var result = await context.QueryAsync(RevParseTopLevelArgs, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, RevParseTopLevelArgs);
            }

            var topLevel = RepositoryLocationParser.ParsePath(result.StandardOutput)
                ?? throw new InvalidDataException("Git returned an invalid worktree root.");
            return RepositoryPaths.ResolveAbsolutePath(topLevel);
        }

        internal static async Task<Branch?> ReadHeadAsync(GitRepositoryContext.Lease lease, CancellationToken cancellationToken)
        {
            var context = lease.Context;
            var name = await RevisionResolver.GetCurrentBranchNameAsync(context, cancellationToken).ConfigureAwait(false);
            if (name != null)
            {
                var canonical = "refs/heads/" + name;
                return await new BranchOperations(context).GetAsync(canonical, cancellationToken).ConfigureAwait(false)
                    ?? CreateHead(name, null);
            }

            // Detached HEAD fallback
            var headCommit = await RevisionResolver.ResolveCommitAsync(context, "HEAD", cancellationToken).ConfigureAwait(false);
            return headCommit == null ? null : CreateHead(null, headCommit);
        }

        internal static Branch CreateHead(string? name, ObjectId? tip, RepositoryStatus? status = null) =>
            new Branch(name ?? "(no branch)", name == null ? "HEAD" : "refs/heads/" + name,
                tip, isRemote: false, isCurrentRepositoryHead: true,
                status?.UpstreamBranchName, status?.AheadBy, status?.BehindBy);
    }
}
