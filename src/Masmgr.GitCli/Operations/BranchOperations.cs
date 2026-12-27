using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    /// <summary>
    /// Operations for listing, creating, deleting, renaming, and tracking Git branches.
    /// </summary>
    public sealed class BranchOperations : IBranchOperations
    {
        private readonly GitRepositoryContext _context;

        internal BranchOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        /// <summary>Lists local (and optionally remote-tracking) branches.</summary>
        public async Task<IReadOnlyList<Branch>> ListAsync(
            bool includeRemote = true,
            CancellationToken cancellationToken = default)
        {
            var args = new List<string>
            {
                "for-each-ref",
                "--format=" + RefParser.BranchWireFormat,
                "refs/heads"
            };

            if (includeRemote)
            {
                args.Add("refs/remotes");
            }

            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return RefParser.ParseBranches(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="ListAsync"/>.</summary>
        public IReadOnlyList<Branch> List(bool includeRemote = true) =>
            SyncRunner.Run(() => ListAsync(includeRemote));

        /// <summary>Gets a branch by friendly or canonical name, or <see langword="null"/> if not found.</summary>
        public async Task<Branch?> GetAsync(string branchName, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(branchName, nameof(branchName), "Branch name cannot be empty.");

            var canonical = branchName.StartsWith("refs/heads/", StringComparison.Ordinal) ||
                branchName.StartsWith("refs/remotes/", StringComparison.Ordinal);
            var local = canonical ? branchName : "refs/heads/" + branchName;
            var remote = "refs/remotes/" + branchName;
            var args = new List<string> { "for-each-ref", "--format=" + RefParser.BranchWireFormat, local };
            if (!canonical)
            {
                args.Add(remote);
            }

            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            var branches = RefParser.ParseBranches(result.StandardOutput);
            return branches.FirstOrDefault(b => string.Equals(b.CanonicalName, local, StringComparison.Ordinal)) ??
                (canonical ? null : branches.FirstOrDefault(b => string.Equals(b.CanonicalName, remote, StringComparison.Ordinal)));
        }

        /// <summary>Synchronous wrapper for <see cref="GetAsync"/>.</summary>
        public Branch? Get(string branchName) => SyncRunner.Run(() => GetAsync(branchName));

        /// <summary>Creates a new local branch at the specified committish (or <c>HEAD</c>).</summary>
        /// <exception cref="InvalidOperationException">No start point was given and HEAD is unborn.</exception>
        public async Task<Branch> AddAsync(
            string name,
            string? committish = null,
            bool allowOverwrite = false,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(name, nameof(name), "Branch name cannot be empty.");

            var args = new List<string> { "branch" };
            if (allowOverwrite)
            {
                args.Add("-f");
            }

            args.Add(name);
            var start = Guard.OptionalOperand(committish, nameof(committish));

            using var lease = await _context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            if (start == null)
            {
                var tip = await RevisionResolver.RequireHeadTipAsync(lease.Context, cancellationToken).ConfigureAwait(false);
                var head = await RevisionResolver.ResolveSymbolicHeadAsync(lease.Context, cancellationToken).ConfigureAwait(false);
                // Keep the full local ref so Git can honor branch.autoSetupMerge without ambiguous short names.
                start = head.LocalBranchReference ?? tip.Sha;
            }
            args.Add(start);
            await lease.Context.RunExclusiveAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            var created = await new BranchOperations(lease.Context).GetAsync("refs/heads/" + name, cancellationToken).ConfigureAwait(false);
            return created ?? throw new InvalidOperationException($"Branch '{name}' was created but could not be found.");
        }

        /// <summary>Synchronous wrapper for <see cref="AddAsync"/>.</summary>
        public Branch Add(string name, string? committish = null, bool allowOverwrite = false) =>
            SyncRunner.Run(() => AddAsync(name, committish, allowOverwrite));

        /// <summary>Deletes a local branch (<c>git branch -d/-D</c>).</summary>
        public Task RemoveAsync(
            string name,
            bool force = false,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(name, nameof(name), "Branch name cannot be empty.");

            return _context.RunExclusiveAsync(
                new[] { "branch", force ? "-D" : "-d", name },
                cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="RemoveAsync"/>.</summary>
        public void Remove(string name, bool force = false) =>
            SyncRunner.Run(() => RemoveAsync(name, force));

        /// <summary>Renames a local branch (<c>git branch -m/-M</c>).</summary>
        public async Task<Branch> RenameAsync(
            string currentName,
            string newName,
            bool allowOverwrite = false,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(currentName, nameof(currentName), "Current branch name cannot be empty.");
            Guard.Operand(newName, nameof(newName), "New branch name cannot be empty.");

            using var lease = await _context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            await lease.Context.RunExclusiveAsync(
                new[] { "branch", allowOverwrite ? "-M" : "-m", currentName, newName },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var renamed = await new BranchOperations(lease.Context).GetAsync("refs/heads/" + newName, cancellationToken).ConfigureAwait(false);
            return renamed ?? throw new InvalidOperationException($"Branch '{newName}' could not be found after rename.");
        }

        /// <summary>Synchronous wrapper for <see cref="RenameAsync"/>.</summary>
        public Branch Rename(string currentName, string newName, bool allowOverwrite = false) =>
            SyncRunner.Run(() => RenameAsync(currentName, newName, allowOverwrite));

        /// <summary>Configures the upstream tracking branch for a local branch.</summary>
        public Task SetUpstreamAsync(
            string localBranchName,
            string upstreamBranchName,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(localBranchName, nameof(localBranchName), "Local branch name cannot be empty.");
            Guard.NotNullOrWhiteSpace(upstreamBranchName, nameof(upstreamBranchName), "Upstream branch name cannot be empty.");

            return _context.RunExclusiveAsync(
                new[] { "branch", "--set-upstream-to=" + upstreamBranchName, localBranchName },
                cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="SetUpstreamAsync"/>.</summary>
        public void SetUpstream(string localBranchName, string upstreamBranchName) =>
            SyncRunner.Run(() => SetUpstreamAsync(localBranchName, upstreamBranchName));
    }
}
