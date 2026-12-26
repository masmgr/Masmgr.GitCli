using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations that mutate the working tree and HEAD state (checkout, merge, abort merge, reset).
    /// </summary>
    internal sealed class WorktreeOperations
    {
        private static readonly string[] MergeAbortArgs = { "merge", "--abort" };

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
            Guard.NotNullOrWhiteSpace(branchOrCommit, nameof(branchOrCommit), "Target branch or commit cannot be empty.");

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
                    args.Add(options.StartPoint!);
                }
            }
            else
            {
                args.Add(branchOrCommit);
            }

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        public Task CheckoutPathsAsync(
            string committishOrBranchSpec,
            IEnumerable<string> paths,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(committishOrBranchSpec, nameof(committishOrBranchSpec), "Committish cannot be empty.");
            Guard.NotNull(paths, nameof(paths));

            var pathList = paths.ToList();
            if (pathList.Count == 0)
            {
                return Task.CompletedTask;
            }

            var args = new List<string> { "checkout", committishOrBranchSpec, "--" };
            args.AddRange(pathList);
            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        public async Task<MergeResult> MergeAsync(
            string branchOrCommit,
            Signature? merger = null,
            MergeOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(branchOrCommit, nameof(branchOrCommit), "Branch or commit cannot be empty.");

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

            var env = GitRepositoryContext.BuildSignatureEnv(merger, merger);

            var result = await _context.RunAsync(
                args,
                environmentVariables: env.Count > 0 ? env : null,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await MergeResultInterpreter
                .InterpretAsync(_context, result, args, cancellationToken)
                .ConfigureAwait(false);
        }

        public Task AbortMergeAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(MergeAbortArgs, cancellationToken: cancellationToken);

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
                args.Add(committish!);
            }

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }
    }
}
