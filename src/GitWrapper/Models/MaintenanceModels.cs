using System;
using System.Collections.Generic;

namespace GitWrapper.Models
{
    /// <summary>
    /// Object database storage statistics returned by `git count-objects -v`.
    /// </summary>
    public sealed class ObjectStorageStats
    {
        public long LooseObjectCount { get; }

        public long LooseSizeKilobytes { get; }

        public long PackedObjectCount { get; }

        public long PackCount { get; }

        public long PackSizeKilobytes { get; }

        public long PrunePackableCount { get; }

        public long GarbageCount { get; }

        public long GarbageSizeKilobytes { get; }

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
    /// Result of running `git fsck`.
    /// </summary>
    public sealed class FsckResult
    {
        public bool IsHealthy { get; }

        public IReadOnlyList<string> Findings { get; }

        public string RawOutput { get; }

        public FsckResult(bool isHealthy, IReadOnlyList<string> findings, string rawOutput)
        {
            IsHealthy = isHealthy;
            Findings = findings ?? Array.Empty<string>();
            RawOutput = rawOutput ?? string.Empty;
        }
    }
}
