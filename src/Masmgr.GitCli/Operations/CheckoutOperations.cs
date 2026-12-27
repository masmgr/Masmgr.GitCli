using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Operations
{
    internal static class CheckoutOperations
    {
        internal static Task CheckoutAsync(
            GitRepositoryContext context,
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

            return context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        internal static Task CheckoutPathsAsync(
            GitRepositoryContext context,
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
            return context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        internal static Task ResetAsync(
            GitRepositoryContext context,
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

            return context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }
    }
}
