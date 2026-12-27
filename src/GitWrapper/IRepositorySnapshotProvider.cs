using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;

namespace GitWrapper
{
    /// <summary>Supplies repository details for a display refresh.</summary>
    public interface IRepositorySnapshotProvider
    {
        /// <summary>Reads repository information, HEAD, status and configured identity.</summary>
        RepositorySnapshot GetSnapshot(StatusOptions? options = null);

        /// <summary>Reads repository information, HEAD, status and configured identity asynchronously.</summary>
        Task<RepositorySnapshot> GetSnapshotAsync(StatusOptions? options = null, CancellationToken cancellationToken = default);
    }
}
