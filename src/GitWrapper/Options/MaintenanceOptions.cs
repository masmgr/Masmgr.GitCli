namespace GitWrapper.Options
{
    public sealed class GcOptions
    {
        public bool Auto { get; set; }

        public bool Aggressive { get; set; }

        /// <summary>
        /// Optional prune expiration (e.g. "now", "2.weeks.ago", "all").
        /// </summary>
        public string? PruneExpire { get; set; }

        public bool NoPrune { get; set; }
    }

    public sealed class PruneOptions
    {
        public string? Expire { get; set; }

        public bool DryRun { get; set; }
    }

    public sealed class RepackOptions
    {
        public bool All { get; set; } = true;

        public bool DeleteRedundantPacks { get; set; } = true;

        public bool WriteBitmapIndex { get; set; }

        public bool Geometric { get; set; }
    }

    public sealed class FsckOptions
    {
        public bool Full { get; set; }

        public bool Strict { get; set; }

        public bool ConnectivityOnly { get; set; }

        public bool NoDangling { get; set; }
    }
}
