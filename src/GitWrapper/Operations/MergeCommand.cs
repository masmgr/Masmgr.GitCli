using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Credentials;
using GitWrapper.Models;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    internal enum MergeOperation
    {
        Merge,
        Squash,
        Pull,
        PullWithRebase,
        CherryPick,
        Revert,
        Rebase
    }

    internal static class MergeCommand
    {
        private static readonly string[] UnmergedIndexArgs = { "ls-files", "--unmerged", "-z" };

        internal static void AppendFastForwardStrategy(List<string> args, FastForwardStrategy strategy)
        {
            switch (strategy)
            {
                case FastForwardStrategy.Default:
                    break;
                case FastForwardStrategy.FastForwardOnly:
                    args.Add("--ff-only");
                    break;
                case FastForwardStrategy.NoFastForward:
                    args.Add("--no-ff");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(strategy), strategy, "Invalid fast-forward strategy.");
            }
        }

        public static async Task<MergeResult> RunAsync(
            GitRepositoryContext context,
            MergeOperation operation,
            IReadOnlyList<string> args,
            CancellationToken cancellationToken,
            Signature? author = null,
            Signature? committer = null,
            string? mergeTarget = null,
            GitCredentials? credentials = null)
        {
            // Keep both HEAD snapshots and conflict inspection under the same write lease.
            using var lease = await context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            var locked = lease.Context;
            var previousHead = await RevisionResolver.ResolveCommitAsync(locked, "HEAD", cancellationToken).ConfigureAwait(false);
            var target = mergeTarget == null ? null
                : await RevisionResolver.ResolveCommitAsync(locked, mergeTarget, cancellationToken).ConfigureAwait(false);

            // Inspect only the index. A failed sequencer command can leave unrelated
            // conflicts from an earlier operation untouched.
            var index = await locked.QueryAsync(UnmergedIndexArgs, throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!index.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(index, UnmergedIndexArgs);
            }
            var hadConflicts = index.StandardOutput.Length != 0;

            var result = await locked.RunExclusiveAsync(
                args,
                environmentVariables: SignatureEnvironment.Create(author, committer),
                credentials: credentials,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await MergeResultInterpreter.InterpretAsync(
                locked, operation, result, args, previousHead, target, hadConflicts, cancellationToken).ConfigureAwait(false);
        }
    }
}
