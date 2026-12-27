using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Interprets git merge / git pull command outcomes into a structured <see cref="MergeResult"/>.
    /// </summary>
    internal static class MergeResultInterpreter
    {
        private static readonly string[] ConflictedDiffArgs = { "diff", "--name-only", "--diff-filter=U", "-z" };
        private static readonly string[] StagedDiffArgs = { "diff", "--cached", "--quiet", "--" };

        public static async Task<MergeResult> InterpretAsync(
            GitRepositoryContext context,
            GitCommandResult result,
            IReadOnlyList<string> args,
            CancellationToken cancellationToken,
            ObjectId? previousHead = null,
            ObjectId? target = null)
        {
            var combined = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput
                : result.StandardOutput + "\n" + result.StandardError;

            if (!result.IsSuccess)
            {
                var conflicts = await GetConflictedFilesAsync(context, cancellationToken).ConfigureAwait(false);
                if (conflicts.Count > 0)
                {
                    var stoppedHead = await ResolveAsync(context, "HEAD", cancellationToken).ConfigureAwait(false);
                    return new MergeResult(MergeStatus.Conflicts, previousHead, stoppedHead, conflicts, combined);
                }

                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            var head = await ResolveAsync(context, "HEAD", cancellationToken).ConfigureAwait(false);
            MergeStatus status;
            if (args[0] == "merge" || args[0] == "pull")
            {
                if (args[0] == "pull")
                {
                    target = await ResolveAsync(context, "FETCH_HEAD", cancellationToken).ConfigureAwait(false);
                }

                status = await ClassifyMergeAsync(context, previousHead, head, target, cancellationToken).ConfigureAwait(false);
                // A configured pull rebase can rewrite local history without --rebase.
                // A merge commit always retains the previous HEAD as an ancestor.
                if (args[0] == "pull" && status == MergeStatus.NonFastForward &&
                    (args.Contains("--rebase") || (previousHead != null && head != null &&
                    !await IsAncestorAsync(context, previousHead, head, cancellationToken).ConfigureAwait(false))))
                {
                    status = MergeStatus.Rebased;
                }
            }
            else if (args[0] == "rebase")
            {
                status = previousHead == head ? MergeStatus.UpToDate : MergeStatus.Rebased;
            }
            else
            {
                status = previousHead == head ? MergeStatus.PendingCommit : MergeStatus.Committed;
            }

            // A repeated squash or an empty cherry-pick can succeed with no staged changes.
            // A normal --no-commit merge still needs a merge commit even for identical trees.
            if (status == MergeStatus.PendingCommit && (args.Contains("--squash") || args[0] == "cherry-pick" || args[0] == "revert"))
            {
                status = await GetStagedStatusAsync(context, cancellationToken).ConfigureAwait(false);
            }

            return new MergeResult(status, previousHead, head, null, combined);
        }

        private static async Task<MergeStatus> GetStagedStatusAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            var result = await context.RunAsync(StagedDiffArgs, throwOnNonZeroExitCode: false,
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
            var result = await context.RunAsync(args, throwOnNonZeroExitCode: false,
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
            var diffResult = await context.RunAsync(
                ConflictedDiffArgs,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!diffResult.IsSuccess || string.IsNullOrEmpty(diffResult.StandardOutput))
            {
                return Array.Empty<string>();
            }

            return diffResult.StandardOutput.Split(ParserPrimitives.NullSeparator, StringSplitOptions.RemoveEmptyEntries);
        }

        public static async Task<ObjectId?> ResolveAsync(
            GitRepositoryContext context, string revision,
            CancellationToken cancellationToken)
        {
            var revResult = await context.RunAsync(
                new[] { "rev-parse", "--verify", revision + "^{commit}" },
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return revResult.IsSuccess && ObjectId.TryParse(revResult.StandardOutput.Trim(), out var id)
                ? id
                : null;
        }
    }
}
