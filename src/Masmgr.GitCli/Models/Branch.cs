using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Represents a local or remote-tracking Git branch.
    /// </summary>
    public sealed class Branch
    {
        /// <summary>Gets the short display name of the branch (for example, <c>main</c> or <c>origin/main</c>).</summary>
        public string FriendlyName { get; }

        /// <summary>Gets the full reference name (for example, <c>refs/heads/main</c>).</summary>
        public string CanonicalName { get; }

        /// <summary>Gets the object ID of the commit at the tip of this branch, if available.</summary>
        public ObjectId? TipId { get; }

        /// <summary>Gets a value indicating whether this is a remote-tracking branch.</summary>
        public bool IsRemote { get; }

        /// <summary>Gets a value indicating whether this branch is the current repository <c>HEAD</c>.</summary>
        public bool IsCurrentRepositoryHead { get; }

        /// <summary>Gets the short name of the tracked upstream branch, if configured.</summary>
        public string? TrackedBranchName { get; }

        /// <summary>Gets the number of commits this branch is ahead of its upstream branch, if known.</summary>
        public int? AheadBy { get; }

        /// <summary>Gets the number of commits this branch is behind its upstream branch, if known.</summary>
        public int? BehindBy { get; }

        /// <summary>Initializes a new instance of <see cref="Branch"/>.</summary>
        public Branch(
            string friendlyName,
            string canonicalName,
            ObjectId? tipId,
            bool isRemote,
            bool isCurrentRepositoryHead,
            string? trackedBranchName = null,
            int? aheadBy = null,
            int? behindBy = null)
        {
            FriendlyName = friendlyName ?? throw new ArgumentNullException(nameof(friendlyName));
            CanonicalName = canonicalName ?? throw new ArgumentNullException(nameof(canonicalName));
            TipId = tipId;
            IsRemote = isRemote;
            IsCurrentRepositoryHead = isCurrentRepositoryHead;
            TrackedBranchName = trackedBranchName;
            AheadBy = aheadBy;
            BehindBy = behindBy;
        }

        /// <inheritdoc />
        public override string ToString() => FriendlyName;
    }
}
