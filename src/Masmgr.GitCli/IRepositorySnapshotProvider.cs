using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli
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
