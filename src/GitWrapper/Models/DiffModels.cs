using System;
using System.Collections.Generic;
using System.Linq;

namespace GitWrapper.Models
{
    /// <summary>
    /// Kind of change applied to a file in a diff.
    /// Aligned with LibGit2Sharp.ChangeKind.
    /// </summary>
    public enum ChangeKind
    {
        Unmodified,
        Added,
        Deleted,
        Modified,
        Renamed,
        Copied,
        Ignored,
        Untracked,
        TypeChanged,
        Unreadable,
        Conflicted
    }

    /// <summary>
    /// Represents a single changed file in a diff.
    /// </summary>
    public sealed class DiffEntry
    {
        public string Path { get; }

        public string? OldPath { get; }

        public ChangeKind Status { get; }

        public int? SimilarityPercentage { get; }

        public int LinesAdded { get; }

        public int LinesDeleted { get; }

        public bool IsBinary { get; }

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

        public override string ToString() => $"{Status}: {Path} (+{LinesAdded}/-{LinesDeleted})";
    }

    /// <summary>
    /// Aggregated diff summary across multiple files.
    /// </summary>
    public sealed class PatchStats
    {
        public IReadOnlyList<DiffEntry> Files { get; }

        public int TotalLinesAdded => Files.Sum(f => f.LinesAdded);

        public int TotalLinesDeleted => Files.Sum(f => f.LinesDeleted);

        public PatchStats(IReadOnlyList<DiffEntry> files)
        {
            Files = files ?? throw new ArgumentNullException(nameof(files));
        }
    }
}
