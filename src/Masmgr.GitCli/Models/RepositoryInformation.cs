using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Metadata about a Git repository, aligned with <c>LibGit2Sharp.RepositoryInformation</c>.
    /// </summary>
    public sealed class RepositoryInformation
    {
        /// <summary>Gets the full path to the <c>.git</c> directory (or bare repository root).</summary>
        public string Path { get; }

        /// <summary>Gets the working directory root, or <see langword="null"/> for bare repositories.</summary>
        public string? WorkingDirectory { get; }

        /// <summary>Gets a value indicating whether the repository is bare.</summary>
        public bool IsBare { get; }

        /// <summary>Gets a value indicating whether <c>HEAD</c> is detached.</summary>
        public bool IsHeadDetached { get; }

        /// <summary>Gets a value indicating whether <c>HEAD</c> points to an unborn branch with no commits yet.</summary>
        public bool IsHeadUnborn { get; }

        /// <summary>Initializes a new instance of <see cref="RepositoryInformation"/>.</summary>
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
