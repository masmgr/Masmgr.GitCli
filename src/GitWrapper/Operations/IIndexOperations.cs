using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    /// <summary>Provides a focused subset of index operations for application services and test doubles.</summary>
    public interface IIndexOperations
    {
        /// <summary>Reads worktree status.</summary>
        RepositoryStatus RetrieveStatus(StatusOptions? options = null);

        /// <summary>Reads worktree status asynchronously.</summary>
        Task<RepositoryStatus> RetrieveStatusAsync(StatusOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Reads a literal file's status.</summary>
        FileStatus GetFileStatus(string path);

        /// <summary>Reads a literal file's status asynchronously.</summary>
        Task<FileStatus> GetFileStatusAsync(string path, CancellationToken cancellationToken = default);
    }
}
