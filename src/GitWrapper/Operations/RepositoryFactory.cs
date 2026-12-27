using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    // Creates the context for a repository, including the lock identity and executor settings.
    internal static class RepositoryFactory
    {
        internal static GitRepositoryContext CreateContext(string root, GitRepositoryOptions? options, string? gitDirectory = null) =>
            new GitRepositoryContext(root, GitExecutorFactory.Create(options), options?.DefaultCredentials,
                options?.MaxConcurrentReads ?? GitRepositoryOptions.DefaultMaxConcurrentReads,
                options?.MaxBlobSizeBytes, options?.MaxBatchSizeBytes, gitDirectory);

        private static GitRepositoryContext CreateDestination(string root, GitRepositoryOptions? options, bool bare)
        {
            var gitDir = bare ? root : RepositoryPaths.ReadGitFile(root) ?? Path.Combine(root, ".git");
            return CreateContext(root, options, gitDir);
        }

        internal static async Task<GitRepositoryContext> InitAsync(
            string path,
            InitOptions? initOptions = null,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            Guard.FilePath(path, nameof(path));

            var fullPath = Path.GetFullPath(path);

            initOptions ??= new InitOptions();
            var args = new List<string> { "init" };
            if (initOptions.IsBare)
            {
                args.Add("--bare");
            }

            if (initOptions.InitialBranchName != null)
            {
                args.Add("--initial-branch=" + Guard.Operand(initOptions.InitialBranchName, nameof(initOptions.InitialBranchName)));
            }

            args.Add(fullPath);

            var context = CreateDestination(fullPath, repositoryOptions, initOptions.IsBare);
            var request = RepositoryCommand.Create(args);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(fullPath);
            await context.ExecuteSetupAsync(request, RepositoryAccess.Exclusive, cancellationToken).ConfigureAwait(false);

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
            Guard.FilePath(workdirPath, nameof(workdirPath));

            var fullPath = Path.GetFullPath(workdirPath);
            cloneOptions ??= new CloneOptions();
            Guard.Positive(cloneOptions.Depth, nameof(cloneOptions.Depth));

            var args = new List<string> { "clone" };
            if (cloneOptions.IsBare)
            {
                args.Add("--bare");
            }

            if (cloneOptions.BranchName != null)
            {
                args.Add("--branch");
                args.Add(Guard.Operand(cloneOptions.BranchName, nameof(cloneOptions.BranchName)));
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

            var context = CreateDestination(fullPath, repositoryOptions, cloneOptions.IsBare);
            var credentials = cloneOptions.Credentials ?? context.DefaultCredentials;

            await context.ExecuteSetupAsync(
                RepositoryCommand.Create(args, credentials: credentials, progress: cloneOptions.Progress),
                RepositoryAccess.Exclusive,
                cancellationToken).ConfigureAwait(false);

            return context;
        }
    }
}
