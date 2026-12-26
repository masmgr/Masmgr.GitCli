using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Operations;
using GitWrapper.Options;

namespace GitWrapper
{
    /// <summary>
    /// High-level abstraction over a Git repository, aligned with LibGit2Sharp.IRepository.
    /// </summary>
    public interface IGitRepository
    {
        string WorkingDirectory { get; }

        IndexOperations Index { get; }

        CommitOperations Commits { get; }

        BranchOperations Branches { get; }

        TagOperations Tags { get; }

        DiffOperations Diff { get; }

        StashOperations Stashes { get; }

        RemoteOperations Remotes { get; }

        NetworkOperations Network { get; }

        ConfigOperations Config { get; }

        ObjectOperations Objects { get; }

        MaintenanceOperations Maintenance { get; }

        Task<RepositoryInformation> GetInfoAsync(CancellationToken cancellationToken = default);
        RepositoryInformation GetInfo();

        Task<Branch?> GetHeadAsync(CancellationToken cancellationToken = default);
        Branch? GetHead();

        Task<RepositoryStatus> RetrieveStatusAsync(StatusOptions? options = null, CancellationToken cancellationToken = default);
        RepositoryStatus RetrieveStatus(StatusOptions? options = null);

        Task StageAsync(string path, StageOptions? options = null, CancellationToken cancellationToken = default);
        void Stage(string path, StageOptions? options = null);
        Task StageAsync(IEnumerable<string> paths, StageOptions? options = null, CancellationToken cancellationToken = default);
        void Stage(IEnumerable<string> paths, StageOptions? options = null);
        Task StageAllAsync(CancellationToken cancellationToken = default);
        void StageAll();

        Task UnstageAsync(string path, CancellationToken cancellationToken = default);
        void Unstage(string path);
        Task UnstageAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default);
        void Unstage(IEnumerable<string> paths);

        Task<Commit> CommitAsync(string message, Signature? author = null, Signature? committer = null, CommitOptions? options = null, CancellationToken cancellationToken = default);
        Commit Commit(string message, Signature? author = null, Signature? committer = null, CommitOptions? options = null);

        Task CheckoutAsync(string branchOrCommit, CheckoutOptions? options = null, CancellationToken cancellationToken = default);
        void Checkout(string branchOrCommit, CheckoutOptions? options = null);
        Task CheckoutPathsAsync(string committishOrBranchSpec, IEnumerable<string> paths, CancellationToken cancellationToken = default);
        void CheckoutPaths(string committishOrBranchSpec, IEnumerable<string> paths);

        Task<MergeResult> MergeAsync(string branchOrCommit, Signature? merger = null, MergeOptions? options = null, CancellationToken cancellationToken = default);
        MergeResult Merge(string branchOrCommit, Signature? merger = null, MergeOptions? options = null);
        Task AbortMergeAsync(CancellationToken cancellationToken = default);
        void AbortMerge();

        Task ResetAsync(ResetMode resetMode, string? committish = null, CancellationToken cancellationToken = default);
        void Reset(ResetMode resetMode, string? committish = null);

        Task<GitCommandResult> ExecuteRawAsync(IReadOnlyList<string> arguments, bool throwOnNonZeroExitCode = true, CancellationToken cancellationToken = default);
        GitCommandResult ExecuteRaw(IReadOnlyList<string> arguments, bool throwOnNonZeroExitCode = true);
    }
}
