using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Operations
{
    /// <summary>Provides a focused subset of network operations for application services and test doubles.</summary>
    public interface INetworkOperations
    {
        /// <summary>Pushes the current branch.</summary>
        void PushCurrentBranch(string? remoteName = null, PushOptions? options = null);

        /// <summary>Pushes the current branch asynchronously.</summary>
        Task PushCurrentBranchAsync(string? remoteName = null, PushOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Pulls the current upstream.</summary>
        MergeResult PullCurrentBranch(Signature? merger = null, PullOptions? options = null);

        /// <summary>Pulls the current upstream asynchronously.</summary>
        Task<MergeResult> PullCurrentBranchAsync(Signature? merger = null, PullOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Fetches all remotes.</summary>
        void FetchAll(FetchOptions? options = null);

        /// <summary>Fetches all remotes asynchronously.</summary>
        Task FetchAllAsync(FetchOptions? options = null, CancellationToken cancellationToken = default);
    }
}
