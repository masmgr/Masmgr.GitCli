using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// File status bit flags aligned with <c>LibGit2Sharp.FileStatus</c>.
    /// </summary>
    [Flags]
    public enum FileStatus
    {
        /// <summary>Path is neither tracked nor present in the working tree.</summary>
        Nonexistent = int.MinValue,

        /// <summary>File has not been modified.</summary>
        Unaltered = 0,

        /// <summary>File is newly added to the index.</summary>
        NewInIndex = 1 << 0,

        /// <summary>File is modified in the index.</summary>
        ModifiedInIndex = 1 << 1,

        /// <summary>File is deleted from the index.</summary>
        DeletedFromIndex = 1 << 2,

        /// <summary>File is renamed in the index.</summary>
        RenamedInIndex = 1 << 3,

        /// <summary>File type changed in the index.</summary>
        TypeChangeInIndex = 1 << 4,

        /// <summary>File is new (untracked) in the working directory.</summary>
        NewInWorkdir = 1 << 7,

        /// <summary>File is modified in the working directory.</summary>
        ModifiedInWorkdir = 1 << 8,

        /// <summary>File is deleted from the working directory.</summary>
        DeletedFromWorkdir = 1 << 9,

        /// <summary>File type changed in the working directory.</summary>
        TypeChangeInWorkdir = 1 << 10,

        /// <summary>File is renamed in the working directory.</summary>
        RenamedInWorkdir = 1 << 11,

        /// <summary>File is ignored by Git ignore rules.</summary>
        Ignored = 1 << 14,

        /// <summary>File has unresolved merge conflicts.</summary>
        Conflicted = 1 << 15
    }

    /// <summary>
    /// Represents the status of a single file in the repository.
    /// </summary>
    public sealed class StatusEntry
    {
        /// <summary>Gets the relative file path.</summary>
        public string FilePath { get; }

        /// <summary>Gets the original relative path if the file was renamed.</summary>
        public string? OldFilePath { get; }

        /// <summary>Gets the combined index and working directory status flags.</summary>
        public FileStatus State { get; }

        /// <summary>Initializes a new instance of <see cref="StatusEntry"/>.</summary>
        public StatusEntry(string filePath, FileStatus state, string? oldFilePath = null)
        {
            FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
            State = state;
            OldFilePath = oldFilePath;
        }

        /// <inheritdoc />
        public override string ToString() => $"{State}: {FilePath}";
    }

    /// <summary>
    /// Represents the working tree and index status of a Git repository,
    /// aligned with <c>LibGit2Sharp.RepositoryStatus</c>.
    /// </summary>
    public sealed class RepositoryStatus : IEnumerable<StatusEntry>
    {
        private readonly IReadOnlyList<StatusEntry> _entries;

        /// <summary>Gets the local branch name, or <see langword="null"/> for a detached or non-local HEAD.</summary>
        public string? BranchName { get; }

        /// <summary>Gets the current <c>HEAD</c> commit ID, or <see langword="null"/> on an unborn branch.</summary>
        public ObjectId? HeadCommitId { get; }

        /// <summary>Gets the tracked upstream branch name, if configured.</summary>
        public string? UpstreamBranchName { get; }

        /// <summary>Gets the number of commits ahead of upstream, if available.</summary>
        public int? AheadBy { get; }

        /// <summary>Gets the number of commits behind upstream, if available.</summary>
        public int? BehindBy { get; }

        /// <summary>Gets all status entries returned by Git.</summary>
        public IReadOnlyList<StatusEntry> Entries => _entries;

        /// <summary>Gets entries newly added to the index.</summary>
        public IEnumerable<StatusEntry> Added =>
            _entries.Where(e => (e.State & FileStatus.NewInIndex) != 0);

        /// <summary>Gets modifications to existing files staged in the index, as in LibGit2Sharp.</summary>
        public IEnumerable<StatusEntry> Staged =>
            _entries.Where(e => (e.State & FileStatus.ModifiedInIndex) != 0);

        /// <summary>Gets all staged additions, modifications, deletions, renames and type changes.</summary>
        public IEnumerable<StatusEntry> AllStaged =>
            _entries.Where(e => (e.State & (FileStatus.NewInIndex | FileStatus.ModifiedInIndex | FileStatus.DeletedFromIndex | FileStatus.RenamedInIndex | FileStatus.TypeChangeInIndex)) != 0);

        /// <summary>Gets entries deleted from the index.</summary>
        public IEnumerable<StatusEntry> Removed =>
            _entries.Where(e => (e.State & FileStatus.DeletedFromIndex) != 0);

        /// <summary>Gets entries deleted from the working directory.</summary>
        public IEnumerable<StatusEntry> Missing =>
            _entries.Where(e => (e.State & FileStatus.DeletedFromWorkdir) != 0);

        /// <summary>Gets entries modified in the working directory.</summary>
        public IEnumerable<StatusEntry> Modified =>
            _entries.Where(e => (e.State & (FileStatus.ModifiedInWorkdir | FileStatus.TypeChangeInWorkdir)) != 0);

        /// <summary>Gets untracked files in the working directory.</summary>
        public IEnumerable<StatusEntry> Untracked =>
            _entries.Where(e => (e.State & FileStatus.NewInWorkdir) != 0);

        /// <summary>Gets ignored files when requested via <c>StatusOptions.IncludeIgnored</c>.</summary>
        public IEnumerable<StatusEntry> Ignored =>
            _entries.Where(e => (e.State & FileStatus.Ignored) != 0);

        /// <summary>Gets entries renamed in the index.</summary>
        public IEnumerable<StatusEntry> RenamedInIndex =>
            _entries.Where(e => (e.State & FileStatus.RenamedInIndex) != 0);

        /// <summary>Gets entries renamed in the working directory.</summary>
        public IEnumerable<StatusEntry> RenamedInWorkDir =>
            _entries.Where(e => (e.State & FileStatus.RenamedInWorkdir) != 0);

        /// <summary>Gets entries with unresolved merge conflicts.</summary>
        public IEnumerable<StatusEntry> Conflicted =>
            _entries.Where(e => (e.State & FileStatus.Conflicted) != 0);

        /// <summary>Gets a value indicating whether the repository has any non-ignored pending changes.</summary>
        public bool IsDirty =>
            _entries.Any(e => e.State != FileStatus.Unaltered && e.State != FileStatus.Ignored);

        /// <summary>Initializes a new instance of <see cref="RepositoryStatus"/>.</summary>
        public RepositoryStatus(
            IReadOnlyList<StatusEntry> entries,
            string? branchName = null,
            ObjectId? headCommitId = null,
            string? upstreamBranchName = null,
            int? aheadBy = null,
            int? behindBy = null)
        {
            _entries = entries ?? throw new ArgumentNullException(nameof(entries));
            BranchName = branchName;
            HeadCommitId = headCommitId;
            UpstreamBranchName = upstreamBranchName;
            AheadBy = aheadBy;
            BehindBy = behindBy;
        }

        /// <inheritdoc />
        public IEnumerator<StatusEntry> GetEnumerator() => _entries.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
