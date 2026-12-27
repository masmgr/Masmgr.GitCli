using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal static class RepositoryDiscovery
    {
        private static readonly string[] RevParseGitDirArgs = { "rev-parse", "--git-dir" };

        internal static GitRepositoryContext OpenExact(string repositoryPath, GitRepositoryOptions? options)
        {
            Guard.FilePath(repositoryPath, nameof(repositoryPath));

            var fullPath = Path.GetFullPath(repositoryPath);
            if (!Directory.Exists(fullPath))
            {
                throw new DirectoryNotFoundException($"Repository directory does not exist: '{fullPath}'.");
            }

            var gitDir = SyncRunner.Run(() => FindExactGitDirectoryAsync(fullPath, options, default))
                ?? throw new RepositoryNotFoundException($"No Git repository at '{fullPath}'. Use OpenFrom to search parent directories.");

            return RepositoryFactory.CreateContext(RepositoryPaths.WorkingRoot(fullPath, gitDir), options, gitDir);
        }

        internal static async Task<string?> DiscoverAsync(
            string startingPath,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            var directory = GetStartingDirectory(startingPath);
            return directory == null
                ? null
                : await FindGitDirectoryAsync(directory, repositoryOptions, cancellationToken).ConfigureAwait(false);
        }

        private static string? GetStartingDirectory(string startingPath)
        {
            if (string.IsNullOrWhiteSpace(startingPath))
            {
                return null;
            }

            var path = Path.GetFullPath(startingPath);
            if (File.Exists(path))
            {
                return Path.GetDirectoryName(path);
            }
            return Directory.Exists(path) ? path : null;
        }

        private static async Task<string?> FindGitDirectoryAsync(
            string fullPath, GitRepositoryOptions? repositoryOptions, CancellationToken cancellationToken)
        {
            var context = RepositoryFactory.CreateContext(RepositoryPaths.WorkingRoot(fullPath), repositoryOptions);
            var result = await context.ExecuteSetupAsync(
                RepositoryCommand.Create(RevParseGitDirArgs, fullPath, throwOnNonZeroExitCode: false),
                RepositoryAccess.Read,
                cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (result.ExitCode == GitException.FatalExitCode &&
                    (result.StandardError.StartsWith("fatal: not a git repository (or any of the parent directories)", StringComparison.Ordinal) ||
                     result.StandardError.StartsWith("fatal: not a git repository (or any parent up to mount point ", StringComparison.Ordinal)))
                {
                    return null;
                }

                throw GitRepositoryContext.CreateClassifiedException(result, RevParseGitDirArgs);
            }

            var gitDir = result.StandardOutput.TrimEnd(ParserPrimitives.LineSeparators);
            if (string.IsNullOrEmpty(gitDir))
            {
                throw new InvalidDataException("Git returned an empty repository path.");
            }

            return RepositoryPaths.ResolveRelativePath(fullPath, gitDir);
        }

        internal static async Task<GitRepositoryContext?> TryOpenFromAsync(
            string startingPath, GitRepositoryOptions? repositoryOptions = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = GetStartingDirectory(startingPath);
            if (directory == null)
            {
                return null;
            }

            var gitDir = await FindGitDirectoryAsync(directory, repositoryOptions, cancellationToken).ConfigureAwait(false);
            if (gitDir == null)
            {
                return null;
            }

            var root = RepositoryPaths.WorkingRoot(directory, gitDir);
            return RepositoryFactory.CreateContext(root, repositoryOptions, gitDir);
        }

        internal static async Task<bool> IsValidAsync(
            string path,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            if (!Directory.Exists(path))
            {
                return false;
            }

            return await FindExactGitDirectoryAsync(Path.GetFullPath(path), repositoryOptions, cancellationToken)
                .ConfigureAwait(false) != null;
        }

        private static async Task<string?> FindExactGitDirectoryAsync(
            string fullPath, GitRepositoryOptions? repositoryOptions, CancellationToken cancellationToken)
        {
            var marker = Path.Combine(fullPath, ".git");
            if (!Directory.Exists(marker) && !File.Exists(marker) && !File.Exists(Path.Combine(fullPath, "HEAD")))
            {
                return null;
            }

            var gitDir = await FindGitDirectoryAsync(fullPath, repositoryOptions, cancellationToken).ConfigureAwait(false);
            return gitDir != null && (File.Exists(marker) || RepositoryPaths.SameDirectory(gitDir, marker) ||
                RepositoryPaths.SameDirectory(gitDir, fullPath)) ? gitDir : null;
        }
    }
}
