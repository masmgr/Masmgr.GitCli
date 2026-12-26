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
        private static readonly string[] VerifyHeadArgs = { "rev-parse", "--verify", "HEAD" };

        public static async Task<MergeResult> InterpretAsync(
            GitRepositoryContext context,
            GitCommandResult result,
            IReadOnlyList<string> args,
            CancellationToken cancellationToken)
        {
            var combined = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput
                : result.StandardOutput + "\n" + result.StandardError;

            if (!result.IsSuccess)
            {
                var conflicts = await GetConflictedFilesAsync(context, cancellationToken).ConfigureAwait(false);
                if (conflicts.Count > 0 ||
                    combined.IndexOf("CONFLICT (", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new MergeResult(MergeStatus.Conflicts, null, conflicts, combined);
                }

                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            var headId = await TryGetHeadIdAsync(context, cancellationToken).ConfigureAwait(false);

            if (combined.IndexOf("Already up to date", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("Already up-to-date", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new MergeResult(MergeStatus.UpToDate, headId, null, combined);
            }

            if (combined.IndexOf("Fast-forward", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new MergeResult(MergeStatus.FastForward, headId, null, combined);
            }

            return new MergeResult(MergeStatus.NonFastForward, headId, null, combined);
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

        private static async Task<ObjectId?> TryGetHeadIdAsync(
            GitRepositoryContext context,
            CancellationToken cancellationToken)
        {
            var revResult = await context.RunAsync(
                VerifyHeadArgs,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return revResult.IsSuccess && ObjectId.TryParse(revResult.StandardOutput.Trim(), out var id)
                ? id
                : null;
        }
    }
}
