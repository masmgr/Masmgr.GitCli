using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    internal static class RepositoryDiscovery
    {
        private static readonly string[] RevParseGitDirArgs = { "rev-parse", "--git-dir" };
        private static readonly string[] LocationArgs = { "rev-parse", "--git-dir", "--is-bare-repository", "--show-cdup" };

        internal static GitRepositoryContext OpenExact(string repositoryPath, GitRepositoryOptions? options)
        {
            Guard.FilePath(repositoryPath, nameof(repositoryPath));

            var fullPath = Path.GetFullPath(repositoryPath);
            if (!Directory.Exists(fullPath))
            {
                throw new DirectoryNotFoundException($"Repository directory does not exist: '{fullPath}'.");
            }

            if (!HasRepositoryMarker(fullPath))
            {
                throw MissingExactRepository(fullPath);
            }

            var settings = new RepositorySettings(options);
            return SyncRunner.Run(() => OpenExactAsync(fullPath, settings, default));
        }

        internal static async Task<GitRepositoryContext> OpenExactAsync(
            string fullPath, RepositorySettings settings, CancellationToken cancellationToken) =>
            await OpenAsync(fullPath, settings, exact: true, cancellationToken).ConfigureAwait(false)
                ?? throw MissingExactRepository(fullPath);

        private static RepositoryNotFoundException MissingExactRepository(string fullPath) =>
            new RepositoryNotFoundException($"No Git repository at '{fullPath}'. Use OpenFrom to search parent directories.");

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
            var output = await QueryAsync(fullPath, new RepositorySettings(repositoryOptions), RevParseGitDirArgs,
                cancellationToken).ConfigureAwait(false);
            if (output == null)
            {
                return null;
            }

            var gitDir = RepositoryLocationParser.ParsePath(output)
                ?? throw new InvalidDataException("Git returned an invalid repository path.");
            return RepositoryPaths.ResolveRelativePath(fullPath, gitDir);
        }

        private static async Task<string?> QueryAsync(string fullPath, RepositorySettings settings,
            string[] arguments, CancellationToken cancellationToken)
        {
            var context = GitRepositoryContext.ForDiscovery(fullPath, settings);
            var result = await context.ExecuteSetupAsync(
                RepositoryCommand.Create(arguments, fullPath, throwOnNonZeroExitCode: false),
                RepositoryAccess.Read,
                cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (result.ExitCode == GitException.FatalExitCode && GitDiagnostics.IsDiscoveryMiss(result.StandardError))
                {
                    return null;
                }

                throw GitRepositoryContext.CreateClassifiedException(result, arguments);
            }

            return result.StandardOutput;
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

            var settings = new RepositorySettings(repositoryOptions);
            return await OpenAsync(directory, settings, exact: false, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<GitRepositoryContext?> OpenAsync(
            string directory, RepositorySettings settings, bool exact, CancellationToken cancellationToken)
        {
            var output = await QueryAsync(directory, settings, LocationArgs, cancellationToken).ConfigureAwait(false);
            if (output == null)
            {
                return null;
            }

            var parsed = RepositoryLocationParser.Parse(output)
                ?? throw new InvalidDataException("Git returned an invalid repository location.");
            var gitDir = RepositoryPaths.ResolveRelativePath(directory, parsed.GitDirectory);
            if (exact && !IsExactDirectory(directory, gitDir))
            {
                return null;
            }

            var location = RepositoryLocation.FromDiscovery(directory, gitDir, parsed.IsBare, parsed.WorkTreePath);
            return GitRepositoryContext.ForRepository(location, settings);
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

            var fullPath = Path.GetFullPath(path);
            if (!HasRepositoryMarker(fullPath))
            {
                return false;
            }

            var gitDir = await FindGitDirectoryAsync(fullPath, repositoryOptions, cancellationToken).ConfigureAwait(false);
            return gitDir != null && IsExactDirectory(fullPath, gitDir);
        }

        private static bool HasRepositoryMarker(string fullPath)
        {
            var marker = Path.Combine(fullPath, ".git");
            return Directory.Exists(marker) || File.Exists(marker) || File.Exists(Path.Combine(fullPath, "HEAD"));
        }

        private static bool IsExactDirectory(string fullPath, string gitDir)
        {
            var marker = Path.Combine(fullPath, ".git");
            return File.Exists(marker) || RepositoryPaths.SameDirectory(gitDir, marker) ||
                RepositoryPaths.SameDirectory(gitDir, fullPath);
        }
    }
}
