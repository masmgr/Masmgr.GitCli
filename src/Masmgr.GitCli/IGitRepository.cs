using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Operations;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli
{
    /// <summary>
    /// High-level abstraction over a Git repository, aligned with <c>LibGit2Sharp.IRepository</c>.
    /// </summary>
    public interface IGitRepository
    {
        /// <summary>Gets the full path to the repository working directory (or bare repository path).</summary>
        string WorkingDirectory { get; }

        /// <summary>Gets index and working-tree operations (status, stage, unstage, remove, move).</summary>
        IndexOperations Index { get; }

        /// <summary>Gets commit creation, history query, and revision lookup operations.</summary>
        CommitOperations Commits { get; }

        /// <summary>Gets branch management operations.</summary>
        BranchOperations Branches { get; }

        /// <summary>Gets tag management operations.</summary>
        TagOperations Tags { get; }

        /// <summary>Gets diff comparison operations.</summary>
        DiffOperations Diff { get; }

        /// <summary>Gets stash management operations.</summary>
        StashOperations Stashes { get; }

        /// <summary>Gets remote configuration operations.</summary>
        RemoteOperations Remotes { get; }

        /// <summary>Gets network operations (fetch, pull, push, ls-remote).</summary>
        NetworkOperations Network { get; }

        /// <summary>Gets Git configuration read/write operations.</summary>
        ConfigOperations Config { get; }

        /// <summary>Gets object and blob reading operations (<c>cat-file</c>, <c>ls-tree</c>).</summary>
        ObjectOperations Objects { get; }

        /// <summary>Gets repository maintenance operations (<c>gc</c>, <c>prune</c>, <c>repack</c>, <c>fsck</c>, <c>commit-graph</c>, <c>clean</c>).</summary>
        MaintenanceOperations Maintenance { get; }

        /// <summary>Gets submodule management operations (<c>git submodule</c>).</summary>
        SubmoduleOperations Submodules { get; }

        /// <summary>Gets linked worktree management operations (<c>git worktree</c>).</summary>
        WorktreeManagementOperations Worktrees { get; }

        /// <summary>Retrieves repository metadata such as git directory, bare state, and HEAD state.</summary>
        Task<RepositoryInformation> GetInfoAsync(CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="GetInfoAsync"/>.</summary>
        RepositoryInformation GetInfo();

        /// <summary>Gets the current local branch, or HEAD when detached or pointing outside local branches. Before the first commit the branch has a null tip.</summary>
        Task<Branch?> GetHeadAsync(CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="GetHeadAsync"/>.</summary>
        Branch? GetHead();

        /// <summary>Retrieves the working tree and index status.</summary>
        Task<RepositoryStatus> RetrieveStatusAsync(StatusOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="RetrieveStatusAsync"/>.</summary>
        RepositoryStatus RetrieveStatus(StatusOptions? options = null);

        /// <summary>Stages a single file path.</summary>
        Task StageAsync(string path, StageOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="StageAsync(string, StageOptions?, CancellationToken)"/>.</summary>
        void Stage(string path, StageOptions? options = null);

        /// <summary>Stages multiple file paths.</summary>
        Task StageAsync(IEnumerable<string> paths, StageOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="StageAsync(IEnumerable{string}, StageOptions?, CancellationToken)"/>.</summary>
        void Stage(IEnumerable<string> paths, StageOptions? options = null);

        /// <summary>Stages all working tree changes.</summary>
        Task StageAllAsync(CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="StageAllAsync"/>.</summary>
        void StageAll();

        /// <summary>Unstages a single file path.</summary>
        Task UnstageAsync(string path, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="UnstageAsync(string, CancellationToken)"/>.</summary>
        void Unstage(string path);

        /// <summary>Unstages multiple file paths.</summary>
        Task UnstageAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="UnstageAsync(IEnumerable{string}, CancellationToken)"/>.</summary>
        void Unstage(IEnumerable<string> paths);

        /// <summary>Creates a new commit from staged changes.</summary>
        Task<Commit> CommitAsync(string message, Signature? author = null, Signature? committer = null, CommitOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="CommitAsync"/>.</summary>
        Commit Commit(string message, Signature? author = null, Signature? committer = null, CommitOptions? options = null);

        /// <summary>Checks out a branch, tag, or commit.</summary>
        Task CheckoutAsync(string branchOrCommit, CheckoutOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="CheckoutAsync"/>.</summary>
        void Checkout(string branchOrCommit, CheckoutOptions? options = null);

        /// <summary>Restores specific file paths from a given committish or branch.</summary>
        Task CheckoutPathsAsync(string committishOrBranchSpec, IEnumerable<string> paths, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="CheckoutPathsAsync"/>.</summary>
        void CheckoutPaths(string committishOrBranchSpec, IEnumerable<string> paths);

        /// <summary>Merges the specified branch or commit into the current <c>HEAD</c>.</summary>
        Task<MergeResult> MergeAsync(string branchOrCommit, Signature? merger = null, MergeOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="MergeAsync"/>.</summary>
        MergeResult Merge(string branchOrCommit, Signature? merger = null, MergeOptions? options = null);

        /// <summary>Aborts an in-progress conflicted merge (<c>git merge --abort</c>).</summary>
        Task AbortMergeAsync(CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="AbortMergeAsync"/>.</summary>
        void AbortMerge();

        /// <summary>Applies changes introduced by an existing commit (<c>git cherry-pick</c>).</summary>
        Task<MergeResult> CherryPickAsync(string committish, Signature? committer = null, CherryPickOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="CherryPickAsync"/>.</summary>
        MergeResult CherryPick(string committish, Signature? committer = null, CherryPickOptions? options = null);

        /// <summary>Aborts an in-progress cherry-pick (<c>git cherry-pick --abort</c>).</summary>
        Task AbortCherryPickAsync(CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="AbortCherryPickAsync"/>.</summary>
        void AbortCherryPick();

        /// <summary>Continues an in-progress cherry-pick after conflicts are resolved (<c>git cherry-pick --continue</c>).</summary>
        Task ContinueCherryPickAsync(CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="ContinueCherryPickAsync"/>.</summary>
        void ContinueCherryPick();

        /// <summary>Creates a new commit that undoes the changes of an existing commit (<c>git revert</c>).</summary>
        Task<MergeResult> RevertAsync(string committish, Signature? committer = null, RevertOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="RevertAsync"/>.</summary>
        MergeResult Revert(string committish, Signature? committer = null, RevertOptions? options = null);

        /// <summary>Aborts an in-progress revert (<c>git revert --abort</c>).</summary>
        Task AbortRevertAsync(CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="AbortRevertAsync"/>.</summary>
        void AbortRevert();

        /// <summary>Continues an in-progress revert after conflicts are resolved (<c>git revert --continue</c>).</summary>
        Task ContinueRevertAsync(CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="ContinueRevertAsync"/>.</summary>
        void ContinueRevert();

        /// <summary>Reapplies commits on top of another base tip (<c>git rebase</c>).</summary>
        Task<MergeResult> RebaseAsync(string upstream, RebaseOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="RebaseAsync"/>.</summary>
        MergeResult Rebase(string upstream, RebaseOptions? options = null);

        /// <summary>Aborts an in-progress rebase (<c>git rebase --abort</c>).</summary>
        Task AbortRebaseAsync(CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="AbortRebaseAsync"/>.</summary>
        void AbortRebase();

        /// <summary>Continues an in-progress rebase after conflicts are resolved (<c>git rebase --continue</c>).</summary>
        Task ContinueRebaseAsync(CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="ContinueRebaseAsync"/>.</summary>
        void ContinueRebase();

        /// <summary>Annotates each line of a file with the commit and author that last modified it (<c>git blame --line-porcelain</c>).</summary>
        Task<IReadOnlyList<BlameLine>> BlameAsync(string filePath, BlameOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="BlameAsync"/>.</summary>
        IReadOnlyList<BlameLine> Blame(string filePath, BlameOptions? options = null);

        /// <summary>Resets <c>HEAD</c> (and optionally index/working tree) according to <paramref name="resetMode"/>.</summary>
        /// <remarks>Omit <paramref name="committish"/> or pass null to target HEAD. A blank target raises <see cref="System.ArgumentException"/>.</remarks>
        Task ResetAsync(ResetMode resetMode, string? committish = null, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="ResetAsync"/>.</summary>
        void Reset(ResetMode resetMode, string? committish = null);

        /// <summary>Executes an arbitrary raw Git CLI command within this repository.</summary>
        Task<GitCommandResult> ExecuteRawAsync(IReadOnlyList<string> arguments, bool throwOnNonZeroExitCode = true, CancellationToken cancellationToken = default);

        /// <summary>Synchronous wrapper for <see cref="ExecuteRawAsync"/>.</summary>
        GitCommandResult ExecuteRaw(IReadOnlyList<string> arguments, bool throwOnNonZeroExitCode = true);
    }
}
