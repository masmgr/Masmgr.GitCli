using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    /// <summary>
    /// Operations for managing linked Git worktrees (<c>git worktree</c>).
    /// </summary>
    public sealed class WorktreeManagementOperations
    {
        private static readonly string[] WorktreeListArgs = { "worktree", "list", "--porcelain" };
        private static readonly string[] WorktreePruneArgs = { "worktree", "prune" };

        private readonly GitRepositoryContext _context;

        internal WorktreeManagementOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        /// <summary>Lists all worktrees attached to the repository (<c>git worktree list --porcelain</c>).</summary>
        public async Task<IReadOnlyList<WorktreeInfo>> ListAsync(CancellationToken cancellationToken = default)
        {
            var result = await _context.QueryAsync(WorktreeListArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
            return WorktreeParser.Parse(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="ListAsync"/>.</summary>
        public IReadOnlyList<WorktreeInfo> List() => SyncRunner.Run(() => ListAsync());

        /// <summary>Creates a new linked worktree at <paramref name="worktreePath"/> (<c>git worktree add</c>).</summary>
        public Task AddAsync(
            string worktreePath,
            string? committish = null,
            WorktreeAddOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.FilePath(worktreePath, nameof(worktreePath));

            options ??= new WorktreeAddOptions();
            var args = new List<string> { "worktree", "add" };

            if (options.Force)
            {
                args.Add("--force");
            }

            if (options.Detach)
            {
                args.Add("--detach");
            }

            if (options.NewBranchName != null)
            {
                args.Add("-b");
                args.Add(Guard.Operand(options.NewBranchName, nameof(options.NewBranchName)));
            }

            args.Add(Path.GetFullPath(worktreePath));
            if (committish != null)
            {
                args.Add(Guard.Operand(committish, nameof(committish)));
            }

            return _context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="AddAsync"/>.</summary>
        public void Add(string worktreePath, string? committish = null, WorktreeAddOptions? options = null) =>
            SyncRunner.Run(() => AddAsync(worktreePath, committish, options));

        /// <summary>Removes a linked worktree (<c>git worktree remove</c>).</summary>
        public Task RemoveAsync(
            string worktreePath,
            bool force = false,
            CancellationToken cancellationToken = default)
        {
            Guard.FilePath(worktreePath, nameof(worktreePath));

            var args = new List<string> { "worktree", "remove" };
            if (force)
            {
                args.Add("--force");
            }

            args.Add(Path.GetFullPath(worktreePath));
            return _context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="RemoveAsync"/>.</summary>
        public void Remove(string worktreePath, bool force = false) =>
            SyncRunner.Run(() => RemoveAsync(worktreePath, force));

        /// <summary>Prunes stale worktree administrative files (<c>git worktree prune</c>).</summary>
        public Task PruneAsync(CancellationToken cancellationToken = default) =>
            _context.RunExclusiveAsync(WorktreePruneArgs, cancellationToken: cancellationToken);

        /// <summary>Synchronous wrapper for <see cref="PruneAsync"/>.</summary>
        public void Prune() => SyncRunner.Run(() => PruneAsync());
    }
}
