using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Represents a single annotated source line returned by <c>git blame --line-porcelain</c>.
    /// </summary>
    public sealed class BlameLine
    {
        /// <summary>Gets the commit object ID that last modified this line.</summary>
        public ObjectId CommitId { get; }

        /// <summary>Gets the 1-based line number in the original commit.</summary>
        public int OriginalLineNumber { get; }

        /// <summary>Gets the 1-based line number in the blamed file.</summary>
        public int FinalLineNumber { get; }

        /// <summary>Gets the author signature and timestamp for this line's commit.</summary>
        public Signature Author { get; }

        /// <summary>Gets the committer signature and timestamp for this line's commit.</summary>
        public Signature Committer { get; }

        /// <summary>Gets the commit summary (subject) line.</summary>
        public string Summary { get; }

        /// <summary>Gets the original filename recorded in the blame entry.</summary>
        public string FileName { get; }

        /// <summary>Gets the text content of the line (without the trailing newline).</summary>
        public string LineContent { get; }

        /// <summary>Initializes a new instance of <see cref="BlameLine"/>.</summary>
        public BlameLine(
            ObjectId commitId,
            int originalLineNumber,
            int finalLineNumber,
            Signature author,
            Signature committer,
            string summary,
            string fileName,
            string lineContent)
        {
            CommitId = commitId ?? throw new ArgumentNullException(nameof(commitId));
            OriginalLineNumber = originalLineNumber;
            FinalLineNumber = finalLineNumber;
            Author = author ?? throw new ArgumentNullException(nameof(author));
            Committer = committer ?? throw new ArgumentNullException(nameof(committer));
            Summary = summary ?? string.Empty;
            FileName = fileName ?? string.Empty;
            LineContent = lineContent ?? string.Empty;
        }

        /// <inheritdoc />
        public override string ToString() => $"{FinalLineNumber}: {CommitId.ShortSha} ({Author.Name}) {LineContent}";
    }

    /// <summary>
    /// Initialization and checkout status of a Git submodule.
    /// </summary>
    public enum SubmoduleStatus
    {
        /// <summary>Submodule is initialized and matches the recorded commit.</summary>
        Initialized,

        /// <summary>Submodule is not initialized (<c>-</c> prefix).</summary>
        Uninitialized,

        /// <summary>Submodule HEAD differs from the commit recorded in the superproject (<c>+</c> prefix).</summary>
        Modified,

        /// <summary>Submodule has merge conflicts (<c>U</c> prefix).</summary>
        MergeConflict
    }

    /// <summary>
    /// Represents a submodule entry returned by <c>git submodule status</c>.
    /// </summary>
    public sealed class SubmoduleInfo
    {
        /// <summary>Gets the relative path of the submodule within the superproject.</summary>
        public string Path { get; }

        /// <summary>Gets the commit object ID associated with the submodule.</summary>
        public ObjectId CommitId { get; }

        /// <summary>Gets the submodule status.</summary>
        public SubmoduleStatus Status { get; }

        /// <summary>Gets the optional describe label (for example, tag or branch name in parentheses).</summary>
        public string? Describe { get; }

        /// <summary>Initializes a new instance of <see cref="SubmoduleInfo"/>.</summary>
        public SubmoduleInfo(string path, ObjectId commitId, SubmoduleStatus status, string? describe = null)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            CommitId = commitId ?? throw new ArgumentNullException(nameof(commitId));
            Status = status;
            Describe = describe;
        }

        /// <inheritdoc />
        public override string ToString() => $"{Path} ({CommitId.ShortSha}, {Status})";
    }

    /// <summary>
    /// Represents a Git worktree entry returned by <c>git worktree list --porcelain</c>.
    /// </summary>
    public sealed class WorktreeInfo
    {
        /// <summary>Gets the full filesystem path to the worktree directory.</summary>
        public string Path { get; }

        /// <summary>Gets the <c>HEAD</c> commit ID of the worktree, or <see langword="null"/> if bare or unborn.</summary>
        public ObjectId? HeadId { get; }

        /// <summary>Gets the checked-out branch name (short form), or <see langword="null"/> if detached or bare.</summary>
        public string? BranchName { get; }

        /// <summary>Gets a value indicating whether this entry is a bare repository.</summary>
        public bool IsBare { get; }

        /// <summary>Gets a value indicating whether the worktree is in detached <c>HEAD</c> state.</summary>
        public bool IsDetached { get; }

        /// <summary>Gets a value indicating whether the worktree is locked.</summary>
        public bool IsLocked { get; }

        /// <summary>Gets a value indicating whether the worktree is marked prunable.</summary>
        public bool IsPrunable { get; }

        /// <summary>Initializes a new instance of <see cref="WorktreeInfo"/>.</summary>
        public WorktreeInfo(
            string path,
            ObjectId? headId,
            string? branchName,
            bool isBare,
            bool isDetached,
            bool isLocked,
            bool isPrunable)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            HeadId = headId;
            BranchName = branchName;
            IsBare = isBare;
            IsDetached = isDetached;
            IsLocked = isLocked;
            IsPrunable = isPrunable;
        }

        /// <inheritdoc />
        public override string ToString() => $"{Path} [{BranchName ?? (IsBare ? "bare" : "detached")}]";
    }
}
