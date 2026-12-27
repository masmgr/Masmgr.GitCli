using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations that mutate the working tree and HEAD state (checkout, merge, cherry-pick, revert, rebase, reset, blame).
    /// </summary>
    internal sealed class WorktreeOperations
    {
        private static readonly string[] MergeAbortArgs = { "merge", "--abort" };
        private static readonly string[] CherryPickAbortArgs = { "cherry-pick", "--abort" };
        private static readonly string[] CherryPickContinueArgs = { "cherry-pick", "--continue" };
        private static readonly string[] RevertAbortArgs = { "revert", "--abort" };
        private static readonly string[] RevertContinueArgs = { "revert", "--continue" };
        private static readonly string[] RebaseAbortArgs = { "rebase", "--abort" };
        private static readonly string[] RebaseContinueArgs = { "rebase", "--continue" };

        private readonly GitRepositoryContext _context;

        public WorktreeOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        public Task CheckoutAsync(
            string branchOrCommit,
            CheckoutOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(branchOrCommit, nameof(branchOrCommit), "Target branch or commit cannot be empty.");

            options ??= new CheckoutOptions();
            var args = new List<string> { "checkout" };

            if (options.Force)
            {
                args.Add("--force");
            }

            if (options.CreateBranch)
            {
                args.Add("-b");
                args.Add(branchOrCommit);
                if (options.StartPoint != null)
                {
                    args.Add(Guard.Operand(options.StartPoint, nameof(options.StartPoint)));
                }
            }
            else
            {
                args.Add(branchOrCommit);
                args.Add("--");
            }

            return _context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        public Task CheckoutPathsAsync(
            string committishOrBranchSpec,
            IEnumerable<string> paths,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(committishOrBranchSpec, nameof(committishOrBranchSpec), "Committish cannot be empty.");
            var pathList = Guard.Paths(paths, nameof(paths));
            if (pathList.Count == 0)
            {
                return Task.CompletedTask;
            }

            var args = new List<string> { "--literal-pathspecs", "checkout", committishOrBranchSpec, "--" };
            args.AddRange(pathList);
            return _context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        public async Task<MergeResult> MergeAsync(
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
            return await command.RunAsync(_context, cancellationToken, author: merger, committer: merger).ConfigureAwait(false);
        }

        public Task AbortMergeAsync(CancellationToken cancellationToken = default) =>
            _context.RunExclusiveAsync(MergeAbortArgs, cancellationToken: cancellationToken);

        public async Task<MergeResult> CherryPickAsync(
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
            return await command.RunAsync(_context, cancellationToken, committer: committer).ConfigureAwait(false);
        }

        public Task AbortCherryPickAsync(CancellationToken cancellationToken = default) =>
            _context.RunExclusiveAsync(CherryPickAbortArgs, cancellationToken: cancellationToken);

        public Task ContinueCherryPickAsync(CancellationToken cancellationToken = default) =>
            _context.RunExclusiveAsync(CherryPickContinueArgs, cancellationToken: cancellationToken);

        public async Task<MergeResult> RevertAsync(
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
            return await command.RunAsync(_context, cancellationToken, author: committer, committer: committer).ConfigureAwait(false);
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

        public Task AbortRevertAsync(CancellationToken cancellationToken = default) =>
            _context.RunExclusiveAsync(RevertAbortArgs, cancellationToken: cancellationToken);

        public Task ContinueRevertAsync(CancellationToken cancellationToken = default) =>
            _context.RunExclusiveAsync(RevertContinueArgs, cancellationToken: cancellationToken);

        public async Task<MergeResult> RebaseAsync(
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
            return await command.RunAsync(_context, cancellationToken).ConfigureAwait(false);
        }

        public Task AbortRebaseAsync(CancellationToken cancellationToken = default) =>
            _context.RunExclusiveAsync(RebaseAbortArgs, cancellationToken: cancellationToken);

        public Task ContinueRebaseAsync(CancellationToken cancellationToken = default) =>
            _context.RunExclusiveAsync(RebaseContinueArgs, cancellationToken: cancellationToken);

        public async Task<IReadOnlyList<BlameLine>> BlameAsync(
            string filePath,
            BlameOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.FilePath(filePath, nameof(filePath));

            options ??= new BlameOptions();
            var args = new List<string> { "blame", "--line-porcelain" };

            if (options.IgnoreWhitespace)
            {
                args.Add("-w");
            }

            Guard.Positive(options.StartLine, nameof(options.StartLine));
            Guard.Positive(options.EndLine, nameof(options.EndLine));
            if (options.EndLine < options.StartLine)
            {
                throw new ArgumentOutOfRangeException(nameof(options), options.EndLine, "End line cannot precede start line.");
            }

            if (options.StartLine.HasValue || options.EndLine.HasValue)
            {
                var start = (options.StartLine ?? 1).ToString(CultureInfo.InvariantCulture);
                var end = options.EndLine.HasValue
                    ? options.EndLine.Value.ToString(CultureInfo.InvariantCulture)
                    : string.Empty;
                args.Add($"-L{start},{end}");
            }

            if (options.RevisionSpec != null)
            {
                args.Add(Guard.Operand(options.RevisionSpec, nameof(options.RevisionSpec)));
            }

            args.Add("--");
            args.Add(filePath.Replace('\\', '/'));

            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return BlameParser.Parse(result.StandardOutput);
        }

        public Task ResetAsync(
            ResetMode resetMode,
            string? committish = null,
            CancellationToken cancellationToken = default)
        {
            var modeFlag = resetMode switch
            {
                ResetMode.Soft => "--soft",
                ResetMode.Mixed => "--mixed",
                ResetMode.Hard => "--hard",
                _ => throw new ArgumentOutOfRangeException(nameof(resetMode), resetMode, null)
            };

            var args = new List<string> { "reset", modeFlag };
            if (committish != null)
            {
                args.Add(Guard.Operand(committish, nameof(committish)));
                // An unknown revision must never become a path to unstage.
                args.Add("--");
            }

            return _context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }
    }
}
