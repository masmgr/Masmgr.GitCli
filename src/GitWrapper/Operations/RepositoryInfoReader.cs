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

            var isHeadUnborn = !infoRes.IsSuccess;
            var parsed = RepositoryInfoParser.Parse(infoRes.StandardOutput, isHeadUnborn)
                ?? throw new InvalidDataException("Git returned invalid repository information.");
            var gitDir = RepositoryPaths.ResolveRelativePath(context.WorkingDirectory, parsed.GitDirectory);
            string? workDir = null;
            if (!parsed.IsBare)
            {
                var topLevelRes = await context.QueryAsync(
                    RevParseTopLevelArgs,
                    throwOnNonZeroExitCode: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!topLevelRes.IsSuccess)
                {
                    throw GitRepositoryContext.CreateClassifiedException(topLevelRes, RevParseTopLevelArgs);
                }
                var topLevel = RepositoryInfoParser.ParseWorkTree(topLevelRes.StandardOutput);
                if (topLevel == null || !Path.IsPathRooted(topLevel))
                {
                    throw new InvalidDataException("Git returned an invalid worktree root.");
                }
                workDir = Path.GetFullPath(topLevel);
            }

            return new RepositoryInformation(gitDir, workDir, parsed.IsBare, parsed.IsHeadDetached, isHeadUnborn);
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
