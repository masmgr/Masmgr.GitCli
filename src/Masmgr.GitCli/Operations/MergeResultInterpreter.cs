using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    /// <summary>
    /// Interprets integration and history-editing commands as a structured <see cref="MergeResult"/>.
    /// </summary>
    internal static class MergeResultInterpreter
    {
        private static readonly string[] ConflictedDiffArgs = { "diff", "--name-only", "--diff-filter=U", "-z" };
        private static readonly string[] StagedDiffArgs = { "diff", "--cached", "--quiet", "--" };

        internal static async Task<MergeResult> InterpretAsync(
            GitRepositoryContext context,
            MergeState before,
            GitCommandResult result,
            IReadOnlyList<string> args,
            CancellationToken cancellationToken)
        {
            var combined = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput
                : result.StandardOutput + "\n" + result.StandardError;

            // Restoring an autostash can leave unresolved paths even when Git exits zero.
            // A pre-existing conflict must never hide the original command error.
            var conflicts = !before.HadConflicts && (!result.IsSuccess || before.CanAutoStash)
                ? await GetConflictedFilesAsync(context, result.IsSuccess, cancellationToken).ConfigureAwait(false)
                : Array.Empty<string>();
            if (!result.IsSuccess && conflicts.Count == 0)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            var head = await RevisionResolver.ResolveHeadTipAsync(context, cancellationToken).ConfigureAwait(false);
            var status = conflicts.Count > 0
                ? MergeStatus.Conflicts
                : await ClassifySuccessAsync(context, before, head, cancellationToken).ConfigureAwait(false);
            return new MergeResult(status, before.Head, head, conflicts, combined);
        }

        private static async Task<MergeStatus> ClassifySuccessAsync(
            GitRepositoryContext context, MergeState before, ObjectId? head, CancellationToken token)
        {
            switch (before.Operation)
            {
                case MergeOperation.Merge:
                case MergeOperation.Squash:
                    var status = await ClassifyMergeAsync(context, before.Head, head, before.Target, token).ConfigureAwait(false);
                    // A repeated squash can be empty. A normal --no-commit merge still needs
                    // a merge commit even when both trees are identical.
                    return before.Operation == MergeOperation.Squash && status == MergeStatus.PendingCommit
                        ? await GetStagedStatusAsync(context, token).ConfigureAwait(false)
                        : status;
                case MergeOperation.Pull:
                case MergeOperation.PullWithRebase:
                    return await ClassifyPullAsync(context, before.Operation, before.Head, head, token).ConfigureAwait(false);
                case MergeOperation.Rebase:
                    return before.Head == head ? MergeStatus.UpToDate : MergeStatus.Rebased;
                case MergeOperation.CherryPick:
                case MergeOperation.Revert:
                    return before.Head == head
                        ? await GetStagedStatusAsync(context, token).ConfigureAwait(false)
                        : MergeStatus.Committed;
                default:
                    throw new ArgumentOutOfRangeException(nameof(before), before.Operation, null);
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
            bool commandSucceeded,
            CancellationToken cancellationToken)
        {
            var diffResult = await context.QueryAsync(
                ConflictedDiffArgs,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!diffResult.IsSuccess)
            {
                // Prefer the mutation's error if both Git commands failed.
                if (commandSucceeded)
                {
                    throw GitRepositoryContext.CreateClassifiedException(diffResult, ConflictedDiffArgs);
                }
                return Array.Empty<string>();
            }

            return diffResult.StandardOutput.Split(ParserPrimitives.NullSeparator, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
