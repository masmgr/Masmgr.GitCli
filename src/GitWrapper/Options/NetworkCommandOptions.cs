using System.Collections.Generic;
using GitWrapper.Credentials;

namespace GitWrapper.Options
{
    public sealed class FetchOptions
    {
        public bool Prune { get; set; }

        public bool FetchTags { get; set; }

        public bool AllRemotes { get; set; }

        public int? Depth { get; set; }

        public IReadOnlyList<string>? RefSpecs { get; set; }

        public GitCredentials? Credentials { get; set; }
    }

    public sealed class PullOptions
    {
        public bool Rebase { get; set; }

        public FastForwardStrategy FastForwardStrategy { get; set; } = FastForwardStrategy.Default;

        public bool Prune { get; set; }

        public GitCredentials? Credentials { get; set; }
    }

    public sealed class PushOptions
    {
        public bool Force { get; set; }

        public bool ForceWithLease { get; set; }

        public bool SetUpstream { get; set; }

        public bool PushTags { get; set; }

        public bool Delete { get; set; }

        public GitCredentials? Credentials { get; set; }
    }
}
