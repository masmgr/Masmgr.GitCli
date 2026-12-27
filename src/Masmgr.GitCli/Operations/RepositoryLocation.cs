using System.IO;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Internal;

namespace Masmgr.GitCli.Operations
{
    // Only open repositories have a fixed location. Discovery, init and clone
    // run with inherited Git locations cleared and choose their own target.
    internal sealed class RepositoryLocation
    {
        private readonly string? _linkedRoot;

        internal string GitDirectory { get; }
        internal string? WorkTree { get; }

        internal string WorkingDirectory => WorkTree ?? GitDirectory;

        private RepositoryLocation(string gitDirectory, string? workTree, string? linkedRoot = null)
        {
            GitDirectory = gitDirectory;
            WorkTree = workTree;
            _linkedRoot = linkedRoot;
        }

        internal static RepositoryLocation ForDestination(string root, bool bare)
        {
            if (bare)
            {
                return new RepositoryLocation(root, null);
            }

            var linked = RepositoryPaths.ReadGitFile(root);
            return new RepositoryLocation(linked ?? Path.Combine(root, ".git"), root, linked == null ? null : root);
        }

        internal static RepositoryLocation FromDiscovery(string directory, string gitDir, bool bare, string? workTreePath)
        {
            if (bare)
            {
                return new RepositoryLocation(gitDir, null);
            }

            // The marker can live outside the configured worktree. Keep its original
            // location for validation even when Git returns an absolute core.worktree.
            var root = RepositoryPaths.WorkingRoot(directory, gitDir);
            var linkedRoot = File.Exists(Path.Combine(root, ".git")) ? root : null;
            if (workTreePath == null && RepositoryPaths.SameDirectory(root, gitDir))
            {
                throw new InvalidDataException($"Cannot locate the worktree for '{gitDir}'. Open it from the worktree directory.");
            }

            var workTree = workTreePath == null ? root : ResolveWorkTree(directory, workTreePath);
            return new RepositoryLocation(gitDir, workTree, linkedRoot);
        }

        private static string ResolveWorkTree(string directory, string path) =>
            Path.IsPathRooted(path) ? RepositoryPaths.ResolveAbsolutePath(path) :
            RepositoryPaths.ResolveRelativePath(directory, path.TrimEnd('/'));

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
