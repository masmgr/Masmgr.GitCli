using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
                if (!string.IsNullOrWhiteSpace(options.StartPoint))
                {
                    args.Add(Guard.Operand(options.StartPoint, nameof(options.StartPoint)));
                }
            }
            else
            {
                args.Add(branchOrCommit);
                args.Add("--");
            }

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        public Task CheckoutPathsAsync(
            string committishOrBranchSpec,
            IEnumerable<string> paths,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(committishOrBranchSpec, nameof(committishOrBranchSpec), "Committish cannot be empty.");
            Guard.NotNull(paths, nameof(paths));

            var pathList = paths.ToList();
            if (pathList.Count == 0)
            {
                return Task.CompletedTask;
            }

            var args = new List<string> { "--literal-pathspecs", "checkout", committishOrBranchSpec, "--" };
            args.AddRange(pathList);
            return _context.RunAsync(args, cancellationToken: cancellationToken);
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
            GitRepositoryContext.AppendFastForwardStrategy(args, options.FastForwardStrategy);

            if (!options.CommitOnSuccess)
            {
                args.Add("--no-commit");
            }

            if (options.Squash)
            {
                args.Add("--squash");
            }

            if (!string.IsNullOrWhiteSpace(options.Message))
            {
                args.Add("-m");
                args.Add(options.Message!);
            }

            args.Add(branchOrCommit);

            using var lease = await _context.LockAsync(true, cancellationToken).ConfigureAwait(false);
            var previousHead = await MergeResultInterpreter.ResolveAsync(lease.Context, "HEAD", cancellationToken).ConfigureAwait(false);
            var target = await MergeResultInterpreter.ResolveAsync(lease.Context, branchOrCommit, cancellationToken).ConfigureAwait(false);
            var env = GitRepositoryContext.BuildSignatureEnv(merger, merger);

            var result = await lease.Context.RunAsync(
                args,
                environmentVariables: env.Count > 0 ? env : null,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await MergeResultInterpreter
                .InterpretAsync(lease.Context, result, args, cancellationToken, previousHead, target)
                .ConfigureAwait(false);
        }

        public Task AbortMergeAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(MergeAbortArgs, cancellationToken: cancellationToken);

        public async Task<MergeResult> CherryPickAsync(
            string committish,
            Signature? committer = null,
            CherryPickOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(committish, nameof(committish), "Committish cannot be empty.");

            options ??= new CherryPickOptions();
            var args = new List<string> { "cherry-pick" };

            if (options.NoCommit)
            {
                args.Add("--no-commit");
            }

            if (options.MainlineParentNumber.HasValue)
            {
                args.Add("-m");
                args.Add(options.MainlineParentNumber.Value.ToString(CultureInfo.InvariantCulture));
            }

            args.Add(committish);

            using var lease = await _context.LockAsync(true, cancellationToken).ConfigureAwait(false);
            var previousHead = await MergeResultInterpreter.ResolveAsync(lease.Context, "HEAD", cancellationToken).ConfigureAwait(false);
            var env = GitRepositoryContext.BuildSignatureEnv(null, committer);
            var result = await lease.Context.RunAsync(
                args,
                environmentVariables: env.Count > 0 ? env : null,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await MergeResultInterpreter
                .InterpretAsync(lease.Context, result, args, cancellationToken, previousHead)
                .ConfigureAwait(false);
        }

        public Task AbortCherryPickAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(CherryPickAbortArgs, cancellationToken: cancellationToken);

        public Task ContinueCherryPickAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(CherryPickContinueArgs, cancellationToken: cancellationToken);

        public async Task<MergeResult> RevertAsync(
            string committish,
            Signature? committer = null,
            RevertOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(committish, nameof(committish), "Committish cannot be empty.");

            options ??= new RevertOptions();
            var args = new List<string> { "revert", "--no-edit" };

            if (options.NoCommit)
            {
                args.Add("--no-commit");
            }

            if (options.MainlineParentNumber.HasValue)
            {
                args.Add("-m");
                args.Add(options.MainlineParentNumber.Value.ToString(CultureInfo.InvariantCulture));
            }

            args.Add(committish);

            using var lease = await _context.LockAsync(true, cancellationToken).ConfigureAwait(false);
            var previousHead = await MergeResultInterpreter.ResolveAsync(lease.Context, "HEAD", cancellationToken).ConfigureAwait(false);
            var env = GitRepositoryContext.BuildSignatureEnv(committer, committer);
            var result = await lease.Context.RunAsync(
                args,
                environmentVariables: env.Count > 0 ? env : null,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await MergeResultInterpreter
                .InterpretAsync(lease.Context, result, args, cancellationToken, previousHead)
                .ConfigureAwait(false);
        }

        public Task AbortRevertAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(RevertAbortArgs, cancellationToken: cancellationToken);

        public Task ContinueRevertAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(RevertContinueArgs, cancellationToken: cancellationToken);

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

            if (!string.IsNullOrWhiteSpace(options.Onto))
            {
                args.Add("--onto");
                args.Add(options.Onto!);
            }

            args.Add(upstream);
            using var lease = await _context.LockAsync(true, cancellationToken).ConfigureAwait(false);
            var previousHead = await MergeResultInterpreter.ResolveAsync(lease.Context, "HEAD", cancellationToken).ConfigureAwait(false);

            var result = await lease.Context.RunAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await MergeResultInterpreter
                .InterpretAsync(lease.Context, result, args, cancellationToken, previousHead)
                .ConfigureAwait(false);
        }

        public Task AbortRebaseAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(RebaseAbortArgs, cancellationToken: cancellationToken);

        public Task ContinueRebaseAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(RebaseContinueArgs, cancellationToken: cancellationToken);

        public async Task<IReadOnlyList<BlameLine>> BlameAsync(
            string filePath,
            BlameOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(filePath, nameof(filePath), "File path cannot be empty.");

            options ??= new BlameOptions();
            var args = new List<string> { "blame", "--line-porcelain" };

            if (options.IgnoreWhitespace)
            {
                args.Add("-w");
            }

            if (options.StartLine.HasValue || options.EndLine.HasValue)
            {
                var start = (options.StartLine ?? 1).ToString(CultureInfo.InvariantCulture);
                var end = options.EndLine.HasValue
                    ? options.EndLine.Value.ToString(CultureInfo.InvariantCulture)
                    : string.Empty;
                args.Add($"-L{start},{end}");
            }

            if (!string.IsNullOrWhiteSpace(options.RevisionSpec))
            {
                args.Add(Guard.Operand(options.RevisionSpec, nameof(options.RevisionSpec)));
            }

            args.Add("--");
            args.Add(filePath.Replace('\\', '/'));

            var result = await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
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
            if (!string.IsNullOrWhiteSpace(committish))
            {
                args.Add(Guard.Operand(committish, nameof(committish)));
            }

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }
    }
}
