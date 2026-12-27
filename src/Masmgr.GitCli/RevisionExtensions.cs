using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Operations;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli
{
    /// <summary>Operations accepting branches and commit objects directly.</summary>
    public static class RevisionExtensions
    {
        /// <summary>Checks out a local branch by name or detaches at a remote or detached tip.</summary>
        public static Task CheckoutAsync(this IGitRepository repo, Branch branch, CheckoutOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).CheckoutAsync(BranchTarget(branch, true), ExistingTarget(options), cancellationToken);

        /// <summary>Checks out a local branch by name or detaches at a remote or detached tip.</summary>
        public static void Checkout(this IGitRepository repo, Branch branch, CheckoutOptions? options = null) =>
            SyncRunner.Run(() => repo.CheckoutAsync(branch, options));

        /// <summary>Checks out the specified commit.</summary>
        public static Task CheckoutAsync(this IGitRepository repo, ICommitReference commit, CheckoutOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).CheckoutAsync(Guard.NotNull(commit, nameof(commit)).Sha, ExistingTarget(options), cancellationToken);

        /// <summary>Checks out the specified commit.</summary>
        public static void Checkout(this IGitRepository repo, ICommitReference commit, CheckoutOptions? options = null) =>
            SyncRunner.Run(() => repo.CheckoutAsync(commit, options));

        /// <summary>Merges the specified branch into HEAD.</summary>
        public static Task<MergeResult> MergeAsync(this IGitRepository repo, Branch branch, Signature? merger = null, MergeOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).MergeAsync(BranchTarget(branch, false), merger, options, cancellationToken);

        /// <summary>Merges the specified branch into HEAD.</summary>
        public static MergeResult Merge(this IGitRepository repo, Branch branch, Signature? merger = null, MergeOptions? options = null) =>
            SyncRunner.Run(() => repo.MergeAsync(branch, merger, options));

        /// <summary>Merges the specified commit into HEAD.</summary>
        public static Task<MergeResult> MergeAsync(this IGitRepository repo, ICommitReference commit, Signature? merger = null, MergeOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).MergeAsync(Guard.NotNull(commit, nameof(commit)).Sha, merger, options, cancellationToken);

        /// <summary>Merges the specified commit into HEAD.</summary>
        public static MergeResult Merge(this IGitRepository repo, ICommitReference commit, Signature? merger = null, MergeOptions? options = null) =>
            SyncRunner.Run(() => repo.MergeAsync(commit, merger, options));

        /// <summary>Resets HEAD to the specified commit.</summary>
        public static Task ResetAsync(this IGitRepository repo, ResetMode resetMode, ICommitReference commit, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).ResetAsync(resetMode, Guard.NotNull(commit, nameof(commit)).Sha, cancellationToken);

        /// <summary>Resets HEAD to the specified commit.</summary>
        public static void Reset(this IGitRepository repo, ResetMode resetMode, ICommitReference commit) =>
            SyncRunner.Run(() => repo.ResetAsync(resetMode, commit));

        /// <summary>Applies the specified commit.</summary>
        public static Task<MergeResult> CherryPickAsync(this IGitRepository repo, ICommitReference commit, Signature? committer = null, CherryPickOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).CherryPickAsync(Guard.NotNull(commit, nameof(commit)).Sha, committer, options, cancellationToken);

        /// <summary>Applies the specified commit.</summary>
        public static MergeResult CherryPick(this IGitRepository repo, ICommitReference commit, Signature? committer = null, CherryPickOptions? options = null) =>
            SyncRunner.Run(() => repo.CherryPickAsync(commit, committer, options));

        /// <summary>Reverts the specified commit.</summary>
        public static Task<MergeResult> RevertAsync(this IGitRepository repo, ICommitReference commit, Signature? committer = null, RevertOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).RevertAsync(Guard.NotNull(commit, nameof(commit)).Sha, committer, options, cancellationToken);

        /// <summary>Reverts the specified commit.</summary>
        public static MergeResult Revert(this IGitRepository repo, ICommitReference commit, Signature? committer = null, RevertOptions? options = null) =>
            SyncRunner.Run(() => repo.RevertAsync(commit, committer, options));

        /// <summary>Creates a branch at the specified commit.</summary>
        public static Task<Branch> AddAsync(this BranchOperations branches, string name, ICommitReference commit, bool allowOverwrite = false, CancellationToken cancellationToken = default) =>
            Guard.NotNull(branches, nameof(branches)).AddAsync(name, Guard.NotNull(commit, nameof(commit)).Sha, allowOverwrite, cancellationToken);

        /// <summary>Creates a branch at the specified commit.</summary>
        public static Branch Add(this BranchOperations branches, string name, ICommitReference commit, bool allowOverwrite = false) =>
            SyncRunner.Run(() => branches.AddAsync(name, commit, allowOverwrite));

        /// <summary>Creates a lightweight tag at the specified commit.</summary>
        public static Task<Tag> AddAsync(this TagOperations tags, string tagName, ICommitReference commit, bool force = false, CancellationToken cancellationToken = default) =>
            Guard.NotNull(tags, nameof(tags)).AddAsync(tagName, new TagOptions { Target = Guard.NotNull(commit, nameof(commit)).Sha, Force = force }, cancellationToken);

        /// <summary>Creates a lightweight tag at the specified commit.</summary>
        public static Tag Add(this TagOperations tags, string tagName, ICommitReference commit, bool force = false) =>
            SyncRunner.Run(() => tags.AddAsync(tagName, commit, force));

        /// <summary>Creates an annotated tag at the specified commit.</summary>
        public static Task<Tag> AddAnnotatedAsync(this TagOperations tags, string tagName, string message, ICommitReference commit, Signature? tagger = null, bool force = false, CancellationToken cancellationToken = default) =>
            Guard.NotNull(tags, nameof(tags)).AddAnnotatedAsync(tagName, message, tagger, new TagOptions { Target = Guard.NotNull(commit, nameof(commit)).Sha, Force = force }, cancellationToken);

        /// <summary>Creates an annotated tag at the specified commit.</summary>
        public static Tag AddAnnotated(this TagOperations tags, string tagName, string message, ICommitReference commit, Signature? tagger = null, bool force = false) =>
            SyncRunner.Run(() => tags.AddAnnotatedAsync(tagName, message, commit, tagger, force));

        /// <summary>Gets commits reachable from the end commit but not the start commit.</summary>
        public static Task<IReadOnlyList<Commit>> GetRangeAsync(this CommitOperations commits, ICommitReference from, ICommitReference to, CancellationToken cancellationToken = default) =>
            Guard.NotNull(commits, nameof(commits)).GetRangeAsync(Guard.NotNull(from, nameof(from)).Sha, Guard.NotNull(to, nameof(to)).Sha, cancellationToken);

        /// <summary>Gets commits reachable from the end commit but not the start commit.</summary>
        public static IReadOnlyList<Commit> GetRange(this CommitOperations commits, ICommitReference from, ICommitReference to) =>
            SyncRunner.Run(() => commits.GetRangeAsync(from, to));

        private static CheckoutOptions? ExistingTarget(CheckoutOptions? options)
        {
            if (options?.CreateBranch == true)
            {
                throw new ArgumentException("Use the string overload to name a new branch.", nameof(options));
            }

            return options;
        }

        private static string BranchTarget(Branch branch, bool checkout)
        {
            Guard.NotNull(branch, nameof(branch));
            if (branch.CanonicalName == "HEAD")
            {
                return branch.TipId?.Sha ?? throw new ArgumentException("Detached HEAD has no commit.", nameof(branch));
            }

            // Checking out refs/heads/name by its full ref would detach HEAD.
            return checkout && !branch.IsRemote ? branch.FriendlyName : branch.CanonicalName;
        }
    }
}
