using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    /// <summary>Provides a focused subset of diff operations for application services and test doubles.</summary>
    public interface IDiffOperations
    {
        /// <summary>Compares revisions.</summary>
        PatchStats Compare(string? fromCommittish = null, string? toCommittish = null, DiffOptions? options = null);

        /// <summary>Compares revisions asynchronously.</summary>
        Task<PatchStats> CompareAsync(string? fromCommittish = null, string? toCommittish = null, DiffOptions? options = null, CancellationToken cancellationToken = default);

        /// <summary>Gets raw revision differences.</summary>
        IReadOnlyList<DiffEntry> CompareRaw(string? fromCommittish = null, string? toCommittish = null, DiffOptions? options = null);

        /// <summary>Gets raw revision differences asynchronously.</summary>
        Task<IReadOnlyList<DiffEntry>> CompareRawAsync(string? fromCommittish = null, string? toCommittish = null, DiffOptions? options = null, CancellationToken cancellationToken = default);
    }
}
