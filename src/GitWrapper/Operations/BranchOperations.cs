using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations for listing, creating, deleting, renaming, and tracking Git branches.
    /// </summary>
    public sealed class BranchOperations
    {
        private readonly GitRepositoryContext _context;

        internal BranchOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        public async Task<IReadOnlyList<Branch>> ListAsync(
            bool includeRemote = true,
            CancellationToken cancellationToken = default)
        {
            var args = new List<string>
            {
                "for-each-ref",
                "--format=" + RefParser.BranchFormat,
                "refs/heads"
            };

            if (includeRemote)
            {
                args.Add("refs/remotes");
            }

            var result = await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return RefParser.ParseBranches(result.StandardOutput);
        }

        public IReadOnlyList<Branch> List(bool includeRemote = true) =>
            SyncRunner.Run(() => ListAsync(includeRemote));

        public async Task<Branch?> GetAsync(string branchName, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(branchName, nameof(branchName), "Branch name cannot be empty.");

            var branches = await ListAsync(includeRemote: true, cancellationToken).ConfigureAwait(false);
            return branches.FirstOrDefault(b =>
                string.Equals(b.FriendlyName, branchName, StringComparison.Ordinal) ||
                string.Equals(b.CanonicalName, branchName, StringComparison.Ordinal));
        }

        public Branch? Get(string branchName) => SyncRunner.Run(() => GetAsync(branchName));

        public async Task<Branch> AddAsync(
            string name,
            string? committish = null,
            bool allowOverwrite = false,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(name, nameof(name), "Branch name cannot be empty.");

            var args = new List<string> { "branch" };
            if (allowOverwrite)
            {
                args.Add("-f");
            }

            args.Add(name);
            if (!string.IsNullOrWhiteSpace(committish))
            {
                args.Add(committish!);
            }

            await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            var created = await GetAsync(name, cancellationToken).ConfigureAwait(false);
            return created ?? throw new InvalidOperationException($"Branch '{name}' was created but could not be found.");
        }

        public Branch Add(string name, string? committish = null, bool allowOverwrite = false) =>
            SyncRunner.Run(() => AddAsync(name, committish, allowOverwrite));

        public Task RemoveAsync(
            string name,
            bool force = false,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(name, nameof(name), "Branch name cannot be empty.");

            return _context.RunAsync(
                new[] { "branch", force ? "-D" : "-d", name },
                cancellationToken: cancellationToken);
        }

        public void Remove(string name, bool force = false) =>
            SyncRunner.Run(() => RemoveAsync(name, force));

        public async Task<Branch> RenameAsync(
            string currentName,
            string newName,
            bool allowOverwrite = false,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(currentName, nameof(currentName), "Current branch name cannot be empty.");
            Guard.NotNullOrWhiteSpace(newName, nameof(newName), "New branch name cannot be empty.");

            await _context.RunAsync(
                new[] { "branch", allowOverwrite ? "-M" : "-m", currentName, newName },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var renamed = await GetAsync(newName, cancellationToken).ConfigureAwait(false);
            return renamed ?? throw new InvalidOperationException($"Branch '{newName}' could not be found after rename.");
        }

        public Branch Rename(string currentName, string newName, bool allowOverwrite = false) =>
            SyncRunner.Run(() => RenameAsync(currentName, newName, allowOverwrite));

        public Task SetUpstreamAsync(
            string localBranchName,
            string upstreamBranchName,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(localBranchName, nameof(localBranchName), "Local branch name cannot be empty.");
            Guard.NotNullOrWhiteSpace(upstreamBranchName, nameof(upstreamBranchName), "Upstream branch name cannot be empty.");

            return _context.RunAsync(
                new[] { "branch", "--set-upstream-to=" + upstreamBranchName, localBranchName },
                cancellationToken: cancellationToken);
        }

        public void SetUpstream(string localBranchName, string upstreamBranchName) =>
            SyncRunner.Run(() => SetUpstreamAsync(localBranchName, upstreamBranchName));
    }
}
