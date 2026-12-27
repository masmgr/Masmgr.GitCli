using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Operations
{
    /// <summary>Provides a focused subset of index operations for application services and test doubles.</summary>
    public interface IIndexOperations
    {
        /// <summary>Reads worktree status.</summary>
        RepositoryStatus RetrieveStatus(StatusOptions? options = null);

        /// <summary>Reads worktree status asynchronously.</summary>
        Task<RepositoryStatus> RetrieveStatusAsync(StatusOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Reads the status of a literal file path with case-sensitive matching.</summary>
        FileStatus GetFileStatus(string path);

        /// <summary>Asynchronously reads the status of a literal file path with case-sensitive matching.</summary>
        Task<FileStatus> GetFileStatusAsync(string path, CancellationToken cancellationToken = default);
    }
}
