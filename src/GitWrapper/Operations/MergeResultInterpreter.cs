using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Interprets integration and history-editing commands as a structured <see cref="MergeResult"/>.
    /// </summary>
    internal static class MergeResultInterpreter
    {
        private static readonly string[] ConflictedDiffArgs = { "diff", "--name-only", "--diff-filter=U", "-z" };
        private static readonly string[] StagedDiffArgs = { "diff", "--cached", "--quiet", "--" };

        public static async Task<MergeResult> InterpretAsync(
            GitRepositoryContext context,
            MergeOperation operation,
            GitCommandResult result,
            IReadOnlyList<string> args,
            ObjectId? previousHead,
            ObjectId? target,
            bool hadConflicts,
            CancellationToken cancellationToken)
        {
            var combined = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput
                : result.StandardOutput + "\n" + result.StandardError;

            if (!result.IsSuccess)
            {
                // Only attribute newly unmerged paths to this operation. A pre-existing
                // conflict must not hide its actual error, such as a bad revision.
                if (hadConflicts)
                {
                    throw GitRepositoryContext.CreateClassifiedException(result, args);
                }

                var conflicts = await GetConflictedFilesAsync(context, cancellationToken).ConfigureAwait(false);
                if (conflicts.Count > 0)
                {
                    var stoppedHead = await RevisionResolver.ResolveCommitAsync(context, "HEAD", cancellationToken).ConfigureAwait(false);
                    return new MergeResult(MergeStatus.Conflicts, previousHead, stoppedHead, conflicts, combined);
                }

                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            var head = await RevisionResolver.ResolveCommitAsync(context, "HEAD", cancellationToken).ConfigureAwait(false);
            var status = await ClassifySuccessAsync(context, operation, previousHead, head, target, cancellationToken).ConfigureAwait(false);
            return new MergeResult(status, previousHead, head, null, combined);
        }

        private static async Task<MergeStatus> ClassifySuccessAsync(
            GitRepositoryContext context, MergeOperation operation, ObjectId? before, ObjectId? after,
            ObjectId? target, CancellationToken token)
        {
            switch (operation)
            {
                case MergeOperation.Merge:
                case MergeOperation.Squash:
                    var status = await ClassifyMergeAsync(context, before, after, target, token).ConfigureAwait(false);
                    // A repeated squash can be empty. A normal --no-commit merge still needs
                    // a merge commit even when both trees are identical.
                    return operation == MergeOperation.Squash && status == MergeStatus.PendingCommit
                        ? await GetStagedStatusAsync(context, token).ConfigureAwait(false)
                        : status;
                case MergeOperation.Pull:
                case MergeOperation.PullWithRebase:
                    return await ClassifyPullAsync(context, operation, before, after, token).ConfigureAwait(false);
                case MergeOperation.Rebase:
                    return before == after ? MergeStatus.UpToDate : MergeStatus.Rebased;
                case MergeOperation.CherryPick:
                case MergeOperation.Revert:
                    return before == after
                        ? await GetStagedStatusAsync(context, token).ConfigureAwait(false)
                        : MergeStatus.Committed;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation), operation, null);
            }
        }

        private static async Task<MergeStatus> ClassifyPullAsync(GitRepositoryContext context,
            MergeOperation operation, ObjectId? before, ObjectId? after, CancellationToken token)
        {
            var target = await RevisionResolver.ResolveCommitAsync(context, "FETCH_HEAD", token).ConfigureAwait(false);
            var status = await ClassifyMergeAsync(context, before, after, target, token).ConfigureAwait(false);
            if (status != MergeStatus.NonFastForward)
            {
                return status;
            }

            // A configured pull rebase can rewrite local history without an explicit flag.
            if (operation == MergeOperation.PullWithRebase || (before != null && after != null &&
                !await IsAncestorAsync(context, before, after, token).ConfigureAwait(false)))
            {
                return MergeStatus.Rebased;
            }
            return status;
        }

        private static async Task<MergeStatus> GetStagedStatusAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            var result = await context.QueryAsync(StagedDiffArgs, throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.ExitCode switch
            {
                0 => MergeStatus.UpToDate,
                1 => MergeStatus.PendingCommit,
                _ => throw GitRepositoryContext.CreateClassifiedException(result, StagedDiffArgs)
            };
        }

        private static async Task<MergeStatus> ClassifyMergeAsync(
            GitRepositoryContext context, ObjectId? before, ObjectId? after, ObjectId? target,
            CancellationToken cancellationToken)
        {
            if (after == null || target == null)
            {
                return MergeStatus.NonFastForward;
            }

            if (before != after)
            {
                return after == target ? MergeStatus.FastForward : MergeStatus.NonFastForward;
            }

            // A squash or a pending --no-commit merge can leave HEAD unchanged.
            return await IsAncestorAsync(context, target, after, cancellationToken).ConfigureAwait(false)
                ? MergeStatus.UpToDate : MergeStatus.PendingCommit;
        }

        private static async Task<bool> IsAncestorAsync(GitRepositoryContext context, ObjectId ancestor,
            ObjectId descendant, CancellationToken cancellationToken)
        {
            var args = new[] { "merge-base", "--is-ancestor", ancestor.Sha, descendant.Sha };
            var result = await context.QueryAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0 && result.ExitCode != 1)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            return result.IsSuccess;
        }

        private static async Task<IReadOnlyList<string>> GetConflictedFilesAsync(
            GitRepositoryContext context,
            CancellationToken cancellationToken)
        {
            var diffResult = await context.QueryAsync(
                ConflictedDiffArgs,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!diffResult.IsSuccess || string.IsNullOrEmpty(diffResult.StandardOutput))
            {
                return Array.Empty<string>();
            }

            return diffResult.StandardOutput.Split(ParserPrimitives.NullSeparator, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
