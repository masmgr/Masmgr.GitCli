using System;
using System.Collections.Generic;

namespace GitWrapper.Models
{
    /// <summary>
    /// Result status of a merge operation.
    /// Aligned with LibGit2Sharp.MergeStatus.
    /// </summary>
    public enum MergeStatus
    {
        UpToDate,
        FastForward,
        NonFastForward,
        Conflicts
    }

    /// <summary>
    /// Represents the outcome of a Git merge or pull operation.
    /// </summary>
    public sealed class MergeResult
    {
        public MergeStatus Status { get; }

        public ObjectId? CommitId { get; }

        public IReadOnlyList<string> ConflictedFiles { get; }

        public string Output { get; }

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
