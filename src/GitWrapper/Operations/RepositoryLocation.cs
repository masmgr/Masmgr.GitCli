using System.IO;
using GitWrapper.Exceptions;
using GitWrapper.Internal;

namespace GitWrapper.Operations
{
    // Only open repositories have a fixed location. Discovery, init and clone
    // run with inherited Git locations cleared and choose their own target.
    internal sealed class RepositoryLocation
    {
        private readonly string? _linkedRoot;

        internal string GitDirectory { get; }
        internal string? WorkTree { get; }

        internal RepositoryLocation(string root, string gitDirectory)
        {
            GitDirectory = gitDirectory;
            if (!RepositoryPaths.SameDirectory(root, gitDirectory))
            {
                WorkTree = root;
                if (!RepositoryPaths.SameDirectory(Path.Combine(root, ".git"), gitDirectory))
                {
                    _linkedRoot = root;
                }
            }
        }

        internal void EnsureAvailable()
        {
            if (!File.Exists(Path.Combine(GitDirectory, "HEAD")))
            {
                throw new RepositoryNotFoundException($"Git directory is no longer available at '{GitDirectory}'.");
            }

            // Pinning the administrative directory alone would let a removed
            // or redirected worktree keep using the old index.
            if (_linkedRoot != null)
            {
                var target = RepositoryPaths.ReadGitFile(_linkedRoot);
                if (target == null || !RepositoryPaths.SameDirectory(target, GitDirectory))
                {
                    throw new RepositoryNotFoundException($"Worktree '{_linkedRoot}' no longer points to '{GitDirectory}'.");
                }
            }
        }
    }
}
