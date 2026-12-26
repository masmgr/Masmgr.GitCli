using System;

namespace GitWrapper.Models
{
    /// <summary>
    /// Metadata about a Git repository.
    /// Aligned with LibGit2Sharp.RepositoryInformation.
    /// </summary>
    public sealed class RepositoryInformation
    {
        public string Path { get; }

        public string? WorkingDirectory { get; }

        public bool IsBare { get; }

        public bool IsHeadDetached { get; }

        public bool IsHeadUnborn { get; }

        public RepositoryInformation(
            string path,
            string? workingDirectory,
            bool isBare,
            bool isHeadDetached,
            bool isHeadUnborn)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            WorkingDirectory = workingDirectory;
            IsBare = isBare;
            IsHeadDetached = isHeadDetached;
            IsHeadUnborn = isHeadUnborn;
        }
    }
}
