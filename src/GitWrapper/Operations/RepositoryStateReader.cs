using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal static class RepositoryStateReader
    {
        private static readonly string[] RevParseTopLevelArgs = { "rev-parse", "--show-toplevel" };
        private static readonly string[] HeadInfoArgs = { "rev-parse", "--git-dir", "--is-bare-repository", "--symbolic-full-name", "--verify", "--quiet", "HEAD" };

        internal static async Task<RepositoryInformation> GetInfoAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            return await ReadInfoAsync(lease.Context, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<Branch?> GetHeadAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            return await ReadHeadAsync(lease.Context, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<RepositorySnapshot> GetSnapshotAsync(
            GitRepositoryContext context, StatusOptions? options, CancellationToken cancellationToken)
        {
            // Keep one reader slot for the entire refresh, including bare and unborn HEAD.
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var locked = lease.Context;
            var info = await ReadInfoAsync(locked, cancellationToken).ConfigureAwait(false);
            RepositoryStatus? status = null;
            Branch? head;
            if (info.IsBare)
            {
                head = await ReadHeadAsync(locked, cancellationToken).ConfigureAwait(false);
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

        private static async Task<RepositoryInformation> ReadInfoAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            var infoRes = await context.QueryAsync(
                HeadInfoArgs, throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!infoRes.IsSuccess && (!infoRes.IsQuietMiss ||
                !await RevisionResolver.IsUnbornHeadAsync(context, cancellationToken).ConfigureAwait(false)))
            {
                throw GitRepositoryContext.CreateClassifiedException(infoRes, HeadInfoArgs);
            }

            var infoLines = infoRes.StandardOutput.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            var gitDirRaw = infoLines.Length > 0 ? infoLines[0] : ".git";
            var gitDir = RepositoryPaths.ResolveRelativePath(context.WorkingDirectory, gitDirRaw);

            var isBare = infoLines.Length > 1 &&
                         string.Equals(infoLines[1].Trim(), "true", StringComparison.OrdinalIgnoreCase);

            string? workDir = null;
            if (!isBare)
            {
                var topLevelRes = await context.QueryAsync(
                    RevParseTopLevelArgs,
                    throwOnNonZeroExitCode: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!topLevelRes.IsSuccess)
                {
                    throw GitRepositoryContext.CreateClassifiedException(topLevelRes, RevParseTopLevelArgs);
                }
                workDir = Path.GetFullPath(topLevelRes.StandardOutput.TrimEnd(ParserPrimitives.LineSeparators));
            }

            var isHeadUnborn = !infoRes.IsSuccess;
            var isHeadDetached = !isHeadUnborn && infoLines.Length > 2 && infoLines[2] == "HEAD";
            return new RepositoryInformation(gitDir, workDir, isBare, isHeadDetached, isHeadUnborn);
        }

        private static async Task<Branch?> ReadHeadAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            var name = await RevisionResolver.GetCurrentBranchNameAsync(context, cancellationToken).ConfigureAwait(false);
            if (name != null)
            {
                var canonical = "refs/heads/" + name;
                return await new BranchOperations(context).GetAsync(canonical, cancellationToken).ConfigureAwait(false)
                    ?? new Branch(name, canonical, null, isRemote: false, isCurrentRepositoryHead: true);
            }

            // Detached HEAD fallback
            var headCommit = await RevisionResolver.ResolveCommitAsync(context, "HEAD", cancellationToken).ConfigureAwait(false);
            return headCommit != null
                ? new Branch("(no branch)", "HEAD", headCommit, isRemote: false, isCurrentRepositoryHead: true)
                : null;
        }
    }
}
