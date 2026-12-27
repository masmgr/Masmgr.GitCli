using System;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Options
{
    /// <summary>Options for <c>git gc</c>.</summary>
    public sealed class GcOptions
    {
        /// <summary>Gets or sets a value indicating whether to run <c>--auto</c> housekeeping only when needed.</summary>
        public bool Auto { get; set; }

        /// <summary>Gets or sets a value indicating whether to pass <c>--aggressive</c> for deeper optimization.</summary>
        public bool Aggressive { get; set; }

        /// <summary>Gets or sets an optional prune expiration (for example, <c>now</c>, <c>2.weeks.ago</c>, or <c>all</c>).</summary>
        public string? PruneExpire { get; set; }

        /// <summary>Gets or sets a value indicating whether to pass <c>--no-prune</c> to keep loose objects.</summary>
        public bool NoPrune { get; set; }

        /// <summary>Gets or sets an optional progress sink receiving parsed <c>--progress</c> updates.</summary>
        public IProgress<GitProgress>? Progress { get; set; }
    }

    /// <summary>Options for <c>git prune</c>.</summary>
    public sealed class PruneOptions
    {
        /// <summary>Gets or sets an optional expiration threshold (for example, <c>now</c> or <c>2.weeks.ago</c>).</summary>
        public string? Expire { get; set; }

        /// <summary>Gets or sets a value indicating whether to pass <c>--dry-run</c> without deleting objects.</summary>
        public bool DryRun { get; set; }
    }

    /// <summary>Options for <c>git repack</c>.</summary>
    public sealed class RepackOptions
    {
        /// <summary>Gets or sets a value indicating whether to pack all objects into a single pack (<c>-a</c>).</summary>
        public bool All { get; set; } = true;

        /// <summary>Gets or sets a value indicating whether to remove redundant packs after repacking (<c>-d</c>).</summary>
        public bool DeleteRedundantPacks { get; set; } = true;

        /// <summary>Gets or sets a value indicating whether to generate a reachability bitmap index (<c>--write-bitmap-index</c>).</summary>
        public bool WriteBitmapIndex { get; set; }

        /// <summary>Gets or sets a value indicating whether to use geometric repacking (<c>--geometric=2</c>). Overrides <see cref="All"/>.</summary>
        public bool Geometric { get; set; }
    }

    /// <summary>Options for <c>git fsck</c>.</summary>
    public sealed class FsckOptions
    {
        /// <summary>Gets or sets a value indicating whether to perform a full object database check (<c>--full</c>).</summary>
        public bool Full { get; set; }

        /// <summary>Gets or sets a value indicating whether to enable strict mode (<c>--strict</c>).</summary>
        public bool Strict { get; set; }

        /// <summary>Gets or sets a value indicating whether to check connectivity only (<c>--connectivity-only</c>).</summary>
        public bool ConnectivityOnly { get; set; }

        /// <summary>Gets or sets a value indicating whether to suppress dangling object reports (<c>--no-dangling</c>).</summary>
        public bool NoDangling { get; set; }
    }
}
