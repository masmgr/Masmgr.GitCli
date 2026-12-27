using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;

namespace GitWrapper.Operations
{
    /// <summary>Provides a focused subset of commit operations for application services and test doubles.</summary>
    public interface ICommitOperations
    {
        /// <summary>Gets recent commits.</summary>
        IReadOnlyList<Commit> GetRecent(int count);

        /// <summary>Gets recent commits asynchronously.</summary>
        Task<IReadOnlyList<Commit>> GetRecentAsync(int count, CancellationToken cancellationToken = default);

        /// <summary>Looks up a commit.</summary>
        Commit? Lookup(string revisionSpec);

        /// <summary>Looks up a commit asynchronously.</summary>
        Task<Commit?> LookupAsync(string revisionSpec, CancellationToken cancellationToken = default);
    }
}
