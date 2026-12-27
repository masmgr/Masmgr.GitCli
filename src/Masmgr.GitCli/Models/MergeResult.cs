using System;
using System.Collections.Generic;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Outcome of a merge, pull, cherry-pick, revert or rebase.
    /// </summary>
    public enum MergeStatus
    {
        /// <summary>Target was already up to date; no changes were made.</summary>
        UpToDate,

        /// <summary>Branch pointer was advanced via fast-forward.</summary>
        FastForward,

        /// <summary>A three-way merge commit was created.</summary>
        NonFastForward,

        /// <summary>Unresolved conflicts remain after integration or automatic stash restoration.</summary>
        Conflicts,

        /// <summary>Changes were applied without advancing HEAD and await a commit.</summary>
        PendingCommit,

        /// <summary>A cherry-pick or revert created a commit.</summary>
        Committed,

        /// <summary>A rebase changed HEAD.</summary>
        Rebased
    }

    /// <summary>
    /// Reports changes to HEAD and any work remaining after a Git operation.
    /// </summary>
    public sealed class MergeResult
    {
        /// <summary>Gets the resulting merge status.</summary>
        public MergeStatus Status { get; }

        /// <summary>Gets whether the operation left unresolved conflicts, including during automatic stash restoration.</summary>
        public bool HasConflicts => Status == MergeStatus.Conflicts;

        /// <summary>Gets whether a successful operation left changes awaiting a commit.</summary>
        public bool RequiresCommit => Status == MergeStatus.PendingCommit;

        /// <summary>Gets HEAD before the operation, if available.</summary>
        public ObjectId? PreviousHeadId { get; }

        /// <summary>Gets HEAD after the operation. It can advance even when restoring an autostash caused conflicts.</summary>
        public ObjectId? ResultingHeadId { get; }

        /// <summary>Gets the resulting <c>HEAD</c> commit ID for a conflict-free result. For conflicts, use <see cref="ResultingHeadId"/>.</summary>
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
            ResultingHeadId = commitId;
            ConflictedFiles = conflictedFiles ?? Array.Empty<string>();
            Output = output ?? string.Empty;
        }

        internal MergeResult(MergeStatus status, ObjectId? before, ObjectId? after,
            IReadOnlyList<string>? conflicts, string output)
            : this(status, status == MergeStatus.Conflicts ? null : after, conflicts, output)
        {
            PreviousHeadId = before;
            ResultingHeadId = after;
        }
    }
}
