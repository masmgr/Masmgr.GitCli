using System;
using System.Collections.Generic;
using System.Linq;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Kind of change applied to a file in a diff, aligned with <c>LibGit2Sharp.ChangeKind</c>.
    /// </summary>
    public enum ChangeKind
    {
        /// <summary>No changes detected.</summary>
        Unmodified,

        /// <summary>File was added.</summary>
        Added,

        /// <summary>File was deleted.</summary>
        Deleted,

        /// <summary>File contents were modified.</summary>
        Modified,

        /// <summary>File was renamed.</summary>
        Renamed,

        /// <summary>File was copied from another path.</summary>
        Copied,

        /// <summary>File is ignored.</summary>
        Ignored,

        /// <summary>File is untracked.</summary>
        Untracked,

        /// <summary>File mode or type changed (for example, regular file to symlink).</summary>
        TypeChanged,

        /// <summary>File could not be read.</summary>
        Unreadable,

        /// <summary>File has unresolved merge conflicts.</summary>
        Conflicted
    }

    /// <summary>
    /// Represents a single changed file in a diff.
    /// </summary>
    public sealed class DiffEntry
    {
        /// <summary>Gets the current or destination relative file path.</summary>
        public string Path { get; }

        /// <summary>Gets the original relative file path for renamed or copied files, if applicable.</summary>
        public string? OldPath { get; }

        /// <summary>Gets the kind of change detected for this file.</summary>
        public ChangeKind Status { get; }

        /// <summary>Gets the source ID from a raw diff, or null if unavailable.</summary>
        public ObjectId? OldObjectId { get; }

        /// <summary>Gets the destination ID from a raw diff, or null if unavailable.</summary>
        public ObjectId? NewObjectId { get; }

        internal DiffEntry(string path, ChangeKind status, string? oldPath, int? score, ObjectId? source, ObjectId? destination)
            : this(path, status, oldPath, score)
        {
            OldObjectId = source;
            NewObjectId = destination;
        }

        /// <summary>Gets the similarity percentage (0-100) for renames or copies, if available.</summary>
        public int? SimilarityPercentage { get; }

        /// <summary>Gets the number of added lines (0 for binary files or name-status-only diffs).</summary>
        public int LinesAdded { get; }

        /// <summary>Gets the number of deleted lines (0 for binary files or name-status-only diffs).</summary>
        public int LinesDeleted { get; }

        /// <summary>Gets a value indicating whether Git classified this file as binary.</summary>
        public bool IsBinary { get; }

        /// <summary>Initializes a new instance of <see cref="DiffEntry"/>.</summary>
        public DiffEntry(
            string path,
            ChangeKind status,
            string? oldPath = null,
            int? similarityPercentage = null,
            int linesAdded = 0,
            int linesDeleted = 0,
            bool isBinary = false)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Status = status;
            OldPath = oldPath;
            SimilarityPercentage = similarityPercentage;
            LinesAdded = linesAdded;
            LinesDeleted = linesDeleted;
            IsBinary = isBinary;
        }

        /// <inheritdoc />
        public override string ToString() => $"{Status}: {Path} (+{LinesAdded}/-{LinesDeleted})";
    }

    /// <summary>
    /// Aggregated diff summary across multiple changed files.
    /// </summary>
    public sealed class PatchStats
    {
        /// <summary>Gets the list of changed file entries.</summary>
        public IReadOnlyList<DiffEntry> Files { get; }

        /// <summary>Gets the total number of lines added across all files.</summary>
        public int TotalLinesAdded => Files.Sum(f => f.LinesAdded);

        /// <summary>Gets the total number of lines deleted across all files.</summary>
        public int TotalLinesDeleted => Files.Sum(f => f.LinesDeleted);

        /// <summary>Initializes a new instance of <see cref="PatchStats"/>.</summary>
        public PatchStats(IReadOnlyList<DiffEntry> files)
        {
            Files = files ?? throw new ArgumentNullException(nameof(files));
        }
    }
}
