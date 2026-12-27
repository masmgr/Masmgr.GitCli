using System;
using System.Collections.Generic;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Options
{
    /// <summary>Options for <c>git fetch</c>.</summary>
    public sealed class FetchOptions
    {
        /// <summary>Gets or sets a value indicating whether to remove obsolete remote-tracking references (<c>--prune</c>).</summary>
        public bool Prune { get; set; }

        /// <summary>Gets or sets a value indicating whether to fetch all tags from the remote (<c>--tags</c>).</summary>
        public bool FetchTags { get; set; }

        /// <summary>Gets or sets whether to fetch all remotes. Pass a null remote and omit refspecs.</summary>
        public bool AllRemotes { get; set; }

        /// <summary>Gets or sets a positive shallow fetch depth (<c>--depth</c>).</summary>
        public int? Depth { get; set; }

        /// <summary>Gets or sets a nonempty list of explicit refspecs to fetch, or null for Git's defaults.</summary>
        public IReadOnlyList<string>? RefSpecs { get; set; }

        /// <summary>Gets or sets optional per-call credentials.</summary>
        public GitCredentials? Credentials { get; set; }

        /// <summary>Gets or sets an optional progress sink receiving parsed <c>--progress</c> updates.</summary>
        public IProgress<GitProgress>? Progress { get; set; }
    }

    /// <summary>Options for <c>git pull</c>.</summary>
    public sealed class PullOptions
    {
        /// <summary>Requests --rebase when true. Otherwise Git uses its configured pull strategy.</summary>
        public bool Rebase { get; set; }

        /// <summary>Gets or sets the fast-forward strategy.</summary>
        public FastForwardStrategy FastForwardStrategy { get; set; } = FastForwardStrategy.Default;

        /// <summary>Gets or sets a value indicating whether to prune obsolete remote-tracking references (<c>--prune</c>).</summary>
        public bool Prune { get; set; }

        /// <summary>Gets or sets optional per-call credentials.</summary>
        public GitCredentials? Credentials { get; set; }
    }

    /// <summary>Options for <c>git push</c>.</summary>
    public sealed class PushOptions
    {
        /// <summary>Gets or sets whether to force push. Cannot be combined with <see cref="ForceWithLease"/>.</summary>
        public bool Force { get; set; }

        /// <summary>Gets or sets a value indicating whether to use <c>--force-with-lease</c>.</summary>
        public bool ForceWithLease { get; set; }

        /// <summary>Gets or sets a value indicating whether to set upstream tracking (<c>--set-upstream</c>).</summary>
        public bool SetUpstream { get; set; }

        /// <summary>Gets or sets a value indicating whether to push all tags (<c>--tags</c>).</summary>
        public bool PushTags { get; set; }

        /// <summary>Gets or sets whether to delete one destination ref. Omit PushTags and SetUpstream.</summary>
        public bool Delete { get; set; }

        /// <summary>Gets or sets optional per-call credentials.</summary>
        public GitCredentials? Credentials { get; set; }

        /// <summary>Gets or sets an optional progress sink receiving parsed <c>--progress</c> updates.</summary>
        public IProgress<GitProgress>? Progress { get; set; }
    }
}
