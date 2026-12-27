using System;
using System.Collections.Generic;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Object database storage statistics returned by <c>git count-objects -v</c>.
    /// </summary>
    public sealed class ObjectStorageStats
    {
        /// <summary>Gets the number of loose objects.</summary>
        public long LooseObjectCount { get; }

        /// <summary>Gets the disk space consumed by loose objects, in kilobytes.</summary>
        public long LooseSizeKilobytes { get; }

        /// <summary>Gets the number of objects stored inside packfiles.</summary>
        public long PackedObjectCount { get; }

        /// <summary>Gets the number of packfiles.</summary>
        public long PackCount { get; }

        /// <summary>Gets the disk space consumed by packfiles, in kilobytes.</summary>
        public long PackSizeKilobytes { get; }

        /// <summary>Gets the number of loose objects that are also present in packs and can be pruned.</summary>
        public long PrunePackableCount { get; }

        /// <summary>Gets the number of non-object garbage files in the object database.</summary>
        public long GarbageCount { get; }

        /// <summary>Gets the disk space consumed by garbage files, in kilobytes.</summary>
        public long GarbageSizeKilobytes { get; }

        /// <summary>Initializes a new instance of <see cref="ObjectStorageStats"/>.</summary>
        public ObjectStorageStats(
            long looseObjectCount,
            long looseSizeKilobytes,
            long packedObjectCount,
            long packCount,
            long packSizeKilobytes,
            long prunePackableCount,
            long garbageCount,
            long garbageSizeKilobytes)
        {
            LooseObjectCount = looseObjectCount;
            LooseSizeKilobytes = looseSizeKilobytes;
            PackedObjectCount = packedObjectCount;
            PackCount = packCount;
            PackSizeKilobytes = packSizeKilobytes;
            PrunePackableCount = prunePackableCount;
            GarbageCount = garbageCount;
            GarbageSizeKilobytes = garbageSizeKilobytes;
        }
    }

    /// <summary>
    /// Result of running <c>git fsck</c>.
    /// </summary>
    public sealed class FsckResult
    {
        /// <summary>Gets a value indicating whether <c>git fsck</c> exited cleanly with code 0.</summary>
        public bool IsHealthy { get; }

        /// <summary>Gets diagnostic lines reported by <c>git fsck</c>.</summary>
        public IReadOnlyList<string> Findings { get; }

        /// <summary>Gets the raw combined output from <c>git fsck</c>.</summary>
        public string RawOutput { get; }

        /// <summary>Initializes a new instance of <see cref="FsckResult"/>.</summary>
        public FsckResult(bool isHealthy, IReadOnlyList<string> findings, string rawOutput)
        {
            IsHealthy = isHealthy;
            Findings = findings ?? Array.Empty<string>();
            RawOutput = rawOutput ?? string.Empty;
        }
    }
}
