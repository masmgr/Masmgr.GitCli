using System;

namespace GitWrapper.Models
{
    /// <summary>
    /// Represents a local or remote-tracking Git branch.
    /// </summary>
    public sealed class Branch
    {
        public string FriendlyName { get; }

        public string CanonicalName { get; }

        public ObjectId? TipId { get; }

        public bool IsRemote { get; }

        public bool IsCurrentRepositoryHead { get; }

        public string? TrackedBranchName { get; }

        public int? AheadBy { get; }

        public int? BehindBy { get; }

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

        public override string ToString() => FriendlyName;
    }
}
