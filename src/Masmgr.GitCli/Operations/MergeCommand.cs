using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Operations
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

    internal sealed class MergeCommand(MergeOperation operation, IReadOnlyList<string> arguments, string? mergeTarget = null)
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

        internal async Task<MergeResult> RunAsync(
            GitRepositoryContext context,
            CancellationToken cancellationToken,
            Signature? author = null,
            Signature? committer = null,
            GitCredentials? credentials = null,
            CredentialTarget? credentialTarget = null)
        {
            // Keep both HEAD snapshots and conflict inspection under the same write lease.
            using var lease = await context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            var locked = lease.Context;
            var before = await CaptureStateAsync(locked, cancellationToken).ConfigureAwait(false);
            var result = await locked.RunExclusiveAsync(
                arguments,
                environmentVariables: SignatureEnvironment.Create(author, committer),
                credentials: credentials,
                target: credentialTarget,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await MergeResultInterpreter.InterpretAsync(
                locked, before, result, arguments, cancellationToken).ConfigureAwait(false);
        }

        private async Task<MergeState> CaptureStateAsync(GitRepositoryContext locked, CancellationToken cancellationToken)
        {
            var previousHead = await RevisionResolver.ResolveHeadTipAsync(locked, cancellationToken).ConfigureAwait(false);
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
            return new MergeState(operation, previousHead, target, hadConflicts: index.StandardOutput.Length != 0);
        }
    }
}
