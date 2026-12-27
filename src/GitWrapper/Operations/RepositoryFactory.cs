using System;
using System.Collections.Generic;
using System.Globalization;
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
    // Creates the context for a repository, including the lock identity and executor settings.
    internal static class RepositoryFactory
    {
        private static readonly string[] RevParseGitDirArgs = { "rev-parse", "--git-dir" };

        internal static GitRepositoryContext OpenExact(string repositoryPath, GitRepositoryOptions? options)
        {
            Guard.NotNullOrWhiteSpace(repositoryPath, nameof(repositoryPath), "Repository path cannot be empty.");

            var fullPath = Path.GetFullPath(repositoryPath);
            if (!Directory.Exists(fullPath))
            {
                throw new DirectoryNotFoundException($"Repository directory does not exist: '{fullPath}'.");
            }

            if (!SyncRunner.Run(() => IsValidAsync(fullPath, options)))
            {
                throw new RepositoryNotFoundException($"No Git repository at '{fullPath}'. Use OpenFrom to search parent directories.");
            }

            return CreateContext(RepositoryPaths.WorkingRoot(fullPath), options);
        }

        private static GitRepositoryContext CreateContext(string root, GitRepositoryOptions? options) =>
            new GitRepositoryContext(root, GitExecutorFactory.Create(options), options?.DefaultCredentials,
                options?.MaxConcurrentReads ?? GitRepositoryOptions.DefaultMaxConcurrentReads,
                options?.MaxBlobSizeBytes, options?.MaxBatchSizeBytes);

        internal static async Task<GitRepositoryContext> InitAsync(
            string path,
            InitOptions? initOptions = null,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(path, nameof(path), "Path cannot be empty.");

            var fullPath = Path.GetFullPath(path);
            Directory.CreateDirectory(fullPath);

            initOptions ??= new InitOptions();
            var args = new List<string> { "init" };
            if (initOptions.IsBare)
            {
                args.Add("--bare");
            }

            if (!string.IsNullOrWhiteSpace(initOptions.InitialBranchName))
            {
                args.Add("--initial-branch=" + initOptions.InitialBranchName);
            }

            args.Add(fullPath);

            var context = CreateContext(fullPath, repositoryOptions);
            await context.ExecuteAsync(new GitCommandRequest(args), RepositoryAccess.Exclusive, cancellationToken).ConfigureAwait(false);

            return context;
        }

        internal static async Task<GitRepositoryContext> CloneAsync(
            string sourceUrl,
            string workdirPath,
            CloneOptions? cloneOptions = null,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(sourceUrl, nameof(sourceUrl), "Source URL cannot be empty.");
            Guard.NotNullOrWhiteSpace(workdirPath, nameof(workdirPath), "Working directory path cannot be empty.");

            var fullPath = Path.GetFullPath(workdirPath);
            cloneOptions ??= new CloneOptions();

            var args = new List<string> { "clone" };
            if (cloneOptions.IsBare)
            {
                args.Add("--bare");
            }

            if (!string.IsNullOrWhiteSpace(cloneOptions.BranchName))
            {
                args.Add("--branch");
                args.Add(cloneOptions.BranchName!);
            }

            if (cloneOptions.RecurseSubmodules)
            {
                args.Add("--recurse-submodules");
            }

            if (cloneOptions.Depth.HasValue)
            {
                args.Add("--depth=" + cloneOptions.Depth.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (cloneOptions.SingleBranch)
            {
                args.Add("--single-branch");
            }

            if (cloneOptions.Progress != null)
            {
                args.Add("--progress");
            }

            args.Add("--");
            args.Add(sourceUrl);
            args.Add(fullPath);

            var context = CreateContext(fullPath, repositoryOptions);
            var credentials = cloneOptions.Credentials ?? context.DefaultCredentials;

            await context.ExecuteAsync(
                new GitCommandRequest(args, credentials: credentials, progress: cloneOptions.Progress),
                RepositoryAccess.Exclusive,
                cancellationToken).ConfigureAwait(false);

            return context;
        }

        internal static async Task<string?> DiscoverAsync(
            string startingPath,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(startingPath))
            {
                return null;
            }

            var fullPath = Path.GetFullPath(startingPath);
            if (File.Exists(fullPath))
            {
                fullPath = Path.GetDirectoryName(fullPath) ?? fullPath;
            }

            if (!Directory.Exists(fullPath))
            {
                return null;
            }

            var context = CreateContext(RepositoryPaths.WorkingRoot(fullPath), repositoryOptions);
            var result = await context.ExecuteAsync(
                new GitCommandRequest(RevParseGitDirArgs, fullPath, throwOnNonZeroExitCode: false),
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
            var gitDir = await DiscoverAsync(startingPath, repositoryOptions, cancellationToken).ConfigureAwait(false);
            if (gitDir == null)
            {
                return null;
            }

            var path = File.Exists(startingPath) ? Path.GetDirectoryName(Path.GetFullPath(startingPath)) : startingPath;
            var root = RepositoryPaths.WorkingRoot(Path.GetFullPath(path ?? gitDir), gitDir);
            return CreateContext(root, repositoryOptions);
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
            var marker = Path.Combine(fullPath, ".git");
            if (!Directory.Exists(marker) && !File.Exists(marker) && !File.Exists(Path.Combine(fullPath, "HEAD")))
            {
                return false;
            }

            var gitDir = await DiscoverAsync(fullPath, repositoryOptions, cancellationToken).ConfigureAwait(false);
            return gitDir != null && (File.Exists(marker) || RepositoryPaths.SameDirectory(gitDir, marker) ||
                RepositoryPaths.SameDirectory(gitDir, fullPath));
        }
    }
}
