using System;

namespace GitWrapper.Models
{
    /// <summary>Repository details collected for a single refresh without persistent caching.</summary>
    public sealed class RepositorySnapshot
    {
        /// <summary>Gets repository paths and HEAD state.</summary>
        public RepositoryInformation Info { get; }

        /// <summary>Gets the current branch or detached HEAD.</summary>
        public Branch? Head { get; }

        /// <summary>Gets worktree status, or null for a bare repository.</summary>
        public RepositoryStatus? Status { get; }

        /// <summary>Gets the effective configured identity, or null when incomplete.</summary>
        public Signature? DefaultSignature { get; }

        /// <summary>Creates a repository snapshot.</summary>
        public RepositorySnapshot(RepositoryInformation info, Branch? head, RepositoryStatus? status, Signature? defaultSignature)
        {
            Info = info ?? throw new ArgumentNullException(nameof(info));
            Head = head;
            Status = status;
            DefaultSignature = defaultSignature;
        }
    }
}
