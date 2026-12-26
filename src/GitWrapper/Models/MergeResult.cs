using System;
using System.Collections.Generic;

namespace GitWrapper.Models
{
    /// <summary>
    /// Result status of a merge or pull operation, aligned with <c>LibGit2Sharp.MergeStatus</c>.
    /// </summary>
    public enum MergeStatus
    {
        /// <summary>Target was already up to date; no changes were made.</summary>
        UpToDate,

        /// <summary>Branch pointer was advanced via fast-forward.</summary>
        FastForward,

        /// <summary>A three-way merge commit was created.</summary>
        NonFastForward,

        /// <summary>Merge stopped due to unresolved conflicts.</summary>
        Conflicts
    }

    /// <summary>
    /// Represents the outcome of a Git merge or pull operation.
    /// </summary>
    public sealed class MergeResult
    {
        /// <summary>Gets the resulting merge status.</summary>
        public MergeStatus Status { get; }

        /// <summary>Gets the resulting <c>HEAD</c> commit ID when the merge succeeded.</summary>
        public ObjectId? CommitId { get; }

        /// <summary>Gets the list of conflicted file paths when <see cref="Status"/> is <see cref="MergeStatus.Conflicts"/>.</summary>
        public IReadOnlyList<string> ConflictedFiles { get; }

        /// <summary>Gets the combined output produced by Git.</summary>
        public string Output { get; }

        /// <summary>Initializes a new instance of <see cref="MergeResult"/>.</summary>
        public MergeResult(
            MergeStatus status,
            ObjectId? commitId = null,
            IReadOnlyList<string>? conflictedFiles = null,
            string? output = null)
        {
            Status = status;
            CommitId = commitId;
            ConflictedFiles = conflictedFiles ?? Array.Empty<string>();
            Output = output ?? string.Empty;
        }
    }
}
