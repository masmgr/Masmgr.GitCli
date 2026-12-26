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
    /// Interprets git merge / git pull command outcomes into a structured <see cref="MergeResult"/>.
    /// </summary>
    internal static class MergeResultInterpreter
    {
        private static readonly string[] ConflictedDiffArgs = { "diff", "--name-only", "--diff-filter=U", "-z" };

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
                    return new MergeResult(MergeStatus.Conflicts, null, conflicts, combined);
                }

                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            var head = await ResolveAsync(context, "HEAD", cancellationToken).ConfigureAwait(false);
            var status = MergeStatus.NonFastForward;
            if (args[0] == "merge" || args[0] == "pull")
            {
                if (args[0] == "pull")
                {
                    target = await ResolveAsync(context, "FETCH_HEAD", cancellationToken).ConfigureAwait(false);
                }

                status = await ClassifyMergeAsync(context, previousHead, head, target, cancellationToken).ConfigureAwait(false);
            }
            else if (args[0] == "rebase" && head != null && previousHead == head)
            {
                status = MergeStatus.UpToDate;
            }

            return new MergeResult(status, head, null, combined);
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
            var args = new[] { "merge-base", "--is-ancestor", target.Sha, after.Sha };
            var result = await context.RunAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.ExitCode > 1)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            return result.IsSuccess ? MergeStatus.UpToDate : MergeStatus.NonFastForward;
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
