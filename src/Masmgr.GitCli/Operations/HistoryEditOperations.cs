using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Operations
{
    internal static class HistoryEditOperations
    {
        private static readonly string[] MergeAbortArgs = { "merge", "--abort" };
        private static readonly string[] CherryPickAbortArgs = { "cherry-pick", "--abort" };
        private static readonly string[] CherryPickContinueArgs = { "cherry-pick", "--continue" };
        private static readonly string[] RevertAbortArgs = { "revert", "--abort" };
        private static readonly string[] RevertContinueArgs = { "revert", "--continue" };
        private static readonly string[] RebaseAbortArgs = { "rebase", "--abort" };
        private static readonly string[] RebaseContinueArgs = { "rebase", "--continue" };

        internal static async Task<MergeResult> MergeAsync(
            GitRepositoryContext context,
            string branchOrCommit,
            Signature? merger = null,
            MergeOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(branchOrCommit, nameof(branchOrCommit), "Branch or commit cannot be empty.");

            options ??= new MergeOptions();
            var args = new List<string> { "merge" };
            MergeCommand.AppendFastForwardStrategy(args, options.FastForwardStrategy);

            if (!options.CommitOnSuccess)
            {
                args.Add("--no-commit");
            }

            var operation = options.Squash ? MergeOperation.Squash : MergeOperation.Merge;
            if (operation == MergeOperation.Squash)
            {
                args.Add("--squash");
            }

            if (options.Message != null)
            {
                args.Add("-m");
                args.Add(Guard.NotNullOrWhiteSpace(options.Message, nameof(options.Message)));
            }

            args.Add(branchOrCommit);

            var command = new MergeCommand(operation, args, branchOrCommit);
            return await command.RunAsync(context, cancellationToken, author: merger, committer: merger).ConfigureAwait(false);
        }

        internal static Task AbortMergeAsync(GitRepositoryContext context, CancellationToken cancellationToken = default) =>
            context.RunExclusiveAsync(MergeAbortArgs, cancellationToken: cancellationToken);

        internal static async Task<MergeResult> CherryPickAsync(
            GitRepositoryContext context,
            string committish,
            Signature? committer = null,
            CherryPickOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(committish, nameof(committish), "Committish cannot be empty.");

            options ??= new CherryPickOptions();
            var args = new List<string> { "cherry-pick" };

            AppendCommitOptions(args, options.NoCommit, options.MainlineParentNumber);
            args.Add(committish);

            var command = new MergeCommand(MergeOperation.CherryPick, args);
            return await command.RunAsync(context, cancellationToken, committer: committer).ConfigureAwait(false);
        }

        internal static Task AbortCherryPickAsync(GitRepositoryContext context, CancellationToken cancellationToken = default) =>
            context.RunExclusiveAsync(CherryPickAbortArgs, cancellationToken: cancellationToken);

        internal static Task ContinueCherryPickAsync(GitRepositoryContext context, CancellationToken cancellationToken = default) =>
            context.RunExclusiveAsync(CherryPickContinueArgs, cancellationToken: cancellationToken);

        internal static async Task<MergeResult> RevertAsync(
            GitRepositoryContext context,
            string committish,
            Signature? committer = null,
            RevertOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(committish, nameof(committish), "Committish cannot be empty.");

            options ??= new RevertOptions();
            var args = new List<string> { "revert", "--no-edit" };

            AppendCommitOptions(args, options.NoCommit, options.MainlineParentNumber);
            args.Add(committish);

            var command = new MergeCommand(MergeOperation.Revert, args);
            return await command.RunAsync(context, cancellationToken, author: committer, committer: committer).ConfigureAwait(false);
        }

        private static void AppendCommitOptions(List<string> args, bool noCommit, int? mainlineParent)
        {
            if (noCommit)
            {
                args.Add("--no-commit");
            }

            Guard.Positive(mainlineParent, nameof(CherryPickOptions.MainlineParentNumber));
            if (mainlineParent.HasValue)
            {
                args.Add("-m");
                args.Add(mainlineParent.Value.ToString(CultureInfo.InvariantCulture));
            }
        }

        internal static Task AbortRevertAsync(GitRepositoryContext context, CancellationToken cancellationToken = default) =>
            context.RunExclusiveAsync(RevertAbortArgs, cancellationToken: cancellationToken);

        internal static Task ContinueRevertAsync(GitRepositoryContext context, CancellationToken cancellationToken = default) =>
            context.RunExclusiveAsync(RevertContinueArgs, cancellationToken: cancellationToken);

        internal static async Task<MergeResult> RebaseAsync(
            GitRepositoryContext context,
            string upstream,
            RebaseOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(upstream, nameof(upstream), "Upstream branch or commit cannot be empty.");

            options ??= new RebaseOptions();
            var args = new List<string> { "rebase" };

            if (options.AutoStash)
            {
                args.Add("--autostash");
            }

            if (options.Onto != null)
            {
                args.Add("--onto");
                args.Add(Guard.Operand(options.Onto, nameof(options.Onto)));
            }

            args.Add(upstream);
            var command = new MergeCommand(MergeOperation.Rebase, args);
            return await command.RunAsync(context, cancellationToken).ConfigureAwait(false);
        }

        internal static Task AbortRebaseAsync(GitRepositoryContext context, CancellationToken cancellationToken = default) =>
            context.RunExclusiveAsync(RebaseAbortArgs, cancellationToken: cancellationToken);

        internal static Task ContinueRebaseAsync(GitRepositoryContext context, CancellationToken cancellationToken = default) =>
            context.RunExclusiveAsync(RebaseContinueArgs,
                environmentVariables: new Dictionary<string, string?> { ["GIT_EDITOR"] = ":" },
                cancellationToken: cancellationToken);
    }
}
