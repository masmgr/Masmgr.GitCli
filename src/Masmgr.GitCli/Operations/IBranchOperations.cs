using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Operations
{
    /// <summary>Provides a focused subset of branch operations for application services and test doubles.</summary>
    public interface IBranchOperations
    {
        /// <summary>Finds a branch.</summary>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716", Justification = "Matches the existing BranchOperations.Get API.")]
        Branch? Get(string branchName);

        /// <summary>Finds a branch asynchronously.</summary>
        Task<Branch?> GetAsync(string branchName, CancellationToken cancellationToken = default);

        /// <summary>Lists branches.</summary>
        IReadOnlyList<Branch> List(bool includeRemote = true);

        /// <summary>Lists branches asynchronously.</summary>
        Task<IReadOnlyList<Branch>> ListAsync(bool includeRemote = true, CancellationToken cancellationToken = default);
    }
}
