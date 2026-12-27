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
        private static readonly string[] LocationArgs = { "rev-parse", "--git-dir", "--is-bare-repository", "--show-cdup" };

        internal static GitRepositoryContext OpenExact(string repositoryPath, GitRepositoryOptions? options)
        {
            Guard.FilePath(repositoryPath, nameof(repositoryPath));

            var fullPath = Path.GetFullPath(repositoryPath);
            if (!Directory.Exists(fullPath))
            {
                throw new DirectoryNotFoundException($"Repository directory does not exist: '{fullPath}'.");
            }

            return SyncRunner.Run(() => OpenExactAsync(fullPath, options, default));
        }

        internal static async Task<GitRepositoryContext> OpenExactAsync(
            string fullPath, GitRepositoryOptions? options, CancellationToken cancellationToken) =>
            await OpenAsync(fullPath, options, exact: true, cancellationToken).ConfigureAwait(false)
                ?? throw new RepositoryNotFoundException($"No Git repository at '{fullPath}'. Use OpenFrom to search parent directories.");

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
            var output = await QueryAsync(fullPath, repositoryOptions, RevParseGitDirArgs, cancellationToken).ConfigureAwait(false);
            var gitDir = output?.TrimEnd(ParserPrimitives.LineSeparators);
            if (gitDir == string.Empty)
            {
                throw new InvalidDataException("Git returned an empty repository path.");
            }

            return gitDir == null ? null : RepositoryPaths.ResolveRelativePath(fullPath, gitDir);
        }

        private static async Task<string?> QueryAsync(string fullPath, GitRepositoryOptions? repositoryOptions,
            string[] arguments, CancellationToken cancellationToken)
        {
            var context = GitRepositoryContext.ForDiscovery(fullPath, repositoryOptions);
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

            return await OpenAsync(directory, repositoryOptions, exact: false, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<GitRepositoryContext?> OpenAsync(
            string directory, GitRepositoryOptions? options, bool exact, CancellationToken cancellationToken)
        {
            if (exact && !HasRepositoryMarker(directory))
            {
                return null;
            }

            var output = await QueryAsync(directory, options, LocationArgs, cancellationToken).ConfigureAwait(false);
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
            return GitRepositoryContext.ForRepository(location, options);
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
