using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Operations
{
    // Initialize or clone under the destination lock before exposing the repository.
    internal static class RepositoryFactory
    {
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

            var destination = RepositoryLocation.ForDestination(fullPath, initOptions.IsBare);
            var settings = new RepositorySettings(repositoryOptions);
            var context = GitRepositoryContext.ForRepository(destination, settings);
            var request = RepositoryCommand.Create(args);
            bool reinitializing;
            using (var lease = await context.AcquireInitializationAsync(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                reinitializing = File.Exists(Path.Combine(destination.GitDirectory, "HEAD"));
                Directory.CreateDirectory(fullPath);
                await lease.Context.ExecuteSetupAsync(request, RepositoryAccess.Exclusive, cancellationToken).ConfigureAwait(false);
            }

            // Reinitialization can preserve an existing core.worktree setting.
            return reinitializing
                ? await RepositoryDiscovery.OpenExactAsync(fullPath, settings, cancellationToken).ConfigureAwait(false)
                : context;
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

            var destination = RepositoryLocation.ForDestination(fullPath, cloneOptions.IsBare);
            var settings = new RepositorySettings(repositoryOptions);
            var context = GitRepositoryContext.ForRepository(destination, settings);
            var credentials = cloneOptions.Credentials ?? context.DefaultCredentials;

            await context.ExecuteSetupAsync(
                RepositoryCommand.Create(args, credentials: credentials, progress: cloneOptions.Progress,
                    target: new CredentialTarget(sourceUrl)),
                RepositoryAccess.Exclusive,
                cancellationToken).ConfigureAwait(false);

            return context;
        }
    }
}
