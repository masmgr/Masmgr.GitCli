using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace GitWrapper.Models
{
    /// <summary>
    /// File status flags aligned with LibGit2Sharp.FileStatus.
    /// </summary>
    [Flags]
    public enum FileStatus
    {
        Unaltered = 0,
        NewInIndex = 1 << 0,
        ModifiedInIndex = 1 << 1,
        DeletedFromIndex = 1 << 2,
        RenamedInIndex = 1 << 3,
        TypeChangeInIndex = 1 << 4,
        NewInWorkdir = 1 << 7,
        ModifiedInWorkdir = 1 << 8,
        DeletedFromWorkdir = 1 << 9,
        TypeChangeInWorkdir = 1 << 10,
        RenamedInWorkdir = 1 << 11,
        Ignored = 1 << 14,
        Conflicted = 1 << 15
    }

    /// <summary>
    /// Represents the status of a single file in the repository.
    /// </summary>
    public sealed class StatusEntry
    {
        public string FilePath { get; }

        public string? OldFilePath { get; }

        public FileStatus State { get; }

        public StatusEntry(string filePath, FileStatus state, string? oldFilePath = null)
        {
            FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
            State = state;
            OldFilePath = oldFilePath;
        }

        public override string ToString() => $"{State}: {FilePath}";
    }

    /// <summary>
    /// Represents the working tree and index status of a Git repository.
    /// Aligned with LibGit2Sharp.RepositoryStatus.
    /// </summary>
    public sealed class RepositoryStatus : IEnumerable<StatusEntry>
    {
        private readonly IReadOnlyList<StatusEntry> _entries;

        public string? BranchName { get; }

        public ObjectId? HeadCommitId { get; }

        public string? UpstreamBranchName { get; }

        public int? AheadBy { get; }

        public int? BehindBy { get; }

        public IReadOnlyList<StatusEntry> Entries => _entries;

        public IEnumerable<StatusEntry> Added =>
            _entries.Where(e => (e.State & FileStatus.NewInIndex) != 0);

        public IEnumerable<StatusEntry> Staged =>
            _entries.Where(e => (e.State & (FileStatus.NewInIndex | FileStatus.ModifiedInIndex | FileStatus.DeletedFromIndex | FileStatus.RenamedInIndex | FileStatus.TypeChangeInIndex)) != 0);

        public IEnumerable<StatusEntry> Removed =>
            _entries.Where(e => (e.State & FileStatus.DeletedFromIndex) != 0);

        public IEnumerable<StatusEntry> Missing =>
            _entries.Where(e => (e.State & FileStatus.DeletedFromWorkdir) != 0);

        public IEnumerable<StatusEntry> Modified =>
            _entries.Where(e => (e.State & (FileStatus.ModifiedInWorkdir | FileStatus.TypeChangeInWorkdir)) != 0);

        public IEnumerable<StatusEntry> Untracked =>
            _entries.Where(e => (e.State & FileStatus.NewInWorkdir) != 0);

        public IEnumerable<StatusEntry> Ignored =>
            _entries.Where(e => (e.State & FileStatus.Ignored) != 0);

        public IEnumerable<StatusEntry> RenamedInIndex =>
            _entries.Where(e => (e.State & FileStatus.RenamedInIndex) != 0);

        public IEnumerable<StatusEntry> RenamedInWorkDir =>
            _entries.Where(e => (e.State & FileStatus.RenamedInWorkdir) != 0);

        public IEnumerable<StatusEntry> Conflicted =>
            _entries.Where(e => (e.State & FileStatus.Conflicted) != 0);

        public bool IsDirty =>
            _entries.Any(e => e.State != FileStatus.Unaltered && e.State != FileStatus.Ignored);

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

        public IEnumerator<StatusEntry> GetEnumerator() => _entries.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
