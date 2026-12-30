using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    /// <summary>
    /// Operations for interacting with remote repositories (fetch, pull, push, ls-remote).
    /// </summary>
    public sealed class NetworkOperations : INetworkOperations
    {
        private readonly GitRepositoryContext _context;

        /// <summary>Gets remote management operations.</summary>
        public RemoteOperations Remotes { get; }

        internal NetworkOperations(GitRepositoryContext context)
        {
            _context = context;
            Remotes = new RemoteOperations(context);
        }

        /// <summary>Fetches refs and objects. Pass a null remote when fetching all remotes.</summary>
        public Task FetchAsync(
            string? remoteName = "origin",
            FetchOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new FetchOptions();
            return FetchCoreAsync(remoteName, options, options.AllRemotes, cancellationToken);
        }

        private Task<GitCommandResult> FetchCoreAsync(string? remoteName, FetchOptions options, bool allRemotes, CancellationToken cancellationToken)
        {
            var args = NetworkArguments.Fetch(remoteName, options, allRemotes);
            return _context.RunExclusiveAsync(
                args,
                credentials: options.Credentials ?? _context.DefaultCredentials,
                target: new CredentialTarget(remoteName),
                progress: options.Progress,
                cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="FetchAsync"/>.</summary>
        public void Fetch(string? remoteName = "origin", FetchOptions? options = null) =>
            SyncRunner.Run(() => FetchAsync(remoteName, options));

        /// <summary>Pulls from the configured upstream or an explicit remote. A branch requires a remote.</summary>
        public async Task<MergeResult> PullAsync(
            string? remoteName = null,
            string? branchName = null,
            Signature? merger = null,
            PullOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new PullOptions();
            var command = NetworkArguments.Pull(remoteName, branchName, options);
            return await command.RunAsync(_context, cancellationToken, author: merger, committer: merger,
                credentials: options.Credentials ?? _context.DefaultCredentials,
                credentialTarget: new CredentialTarget(remoteName)).ConfigureAwait(false);
        }

        /// <summary>Synchronous wrapper for <see cref="PullAsync"/>.</summary>
        public MergeResult Pull(
            string? remoteName = null,
            string? branchName = null,
            Signature? merger = null,
            PullOptions? options = null) =>
            SyncRunner.Run(() => PullAsync(remoteName, branchName, merger, options));

        /// <summary>Updates remote refs along with associated objects (<c>git push</c>).</summary>
        public Task PushAsync(
            string remoteName = "origin",
            string? refSpec = null,
            PushOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new PushOptions();
            var args = NetworkArguments.Push(remoteName, refSpec, options);
            return _context.RunExclusiveAsync(
                args,
                credentials: options.Credentials ?? _context.DefaultCredentials,
                target: new CredentialTarget(remoteName),
                progress: options.Progress,
                cancellationToken: cancellationToken);
        }

        /// <summary>Pushes a refspec to the given remote.</summary>
        public void Push(string remoteName = "origin", string? refSpec = null, PushOptions? options = null) =>
            SyncRunner.Run(() => PushAsync(remoteName, refSpec, options));

        /// <summary>Fetches all configured remotes.</summary>
        public Task FetchAllAsync(FetchOptions? options = null, CancellationToken cancellationToken = default) =>
            FetchCoreAsync(null, options ?? new FetchOptions(), allRemotes: true, cancellationToken);

        /// <summary>Fetches all configured remotes.</summary>
        public void FetchAll(FetchOptions? options = null) => SyncRunner.Run(() => FetchAllAsync(options));

        /// <summary>Pushes the current branch to its upstream or to a same-named branch on an explicit remote.</summary>
        public Task PushCurrentBranchAsync(string? remoteName = null, PushOptions? options = null, CancellationToken cancellationToken = default) =>
            PushBranchAsync(null, remoteName, options, cancellationToken);

        /// <summary>Pushes the current branch to its upstream or a specified remote.</summary>
        public void PushCurrentBranch(string? remoteName = null, PushOptions? options = null) =>
            SyncRunner.Run(() => PushCurrentBranchAsync(remoteName, options));

        /// <summary>Pushes a local branch to its configured upstream.</summary>
        public Task PushAsync(Branch branch, PushOptions? options = null, CancellationToken cancellationToken = default)
        {
            Guard.NotNull(branch, nameof(branch));
            if (branch.IsRemote || !branch.CanonicalName.StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                throw new ArgumentException("Expected a local branch.", nameof(branch));
            }

            return PushBranchAsync(branch.CanonicalName, null, options, cancellationToken);
        }

        /// <summary>Pushes a local branch to its configured upstream.</summary>
        public void Push(Branch branch, PushOptions? options = null) => SyncRunner.Run(() => PushAsync(branch, options));

        private async Task PushBranchAsync(string? local, string? remoteName, PushOptions? options, CancellationToken cancellationToken)
        {
            if (remoteName != null)
            {
                Guard.NotNullOrWhiteSpace(remoteName, nameof(remoteName));
            }

            options ??= new PushOptions();
            var buildPush = NetworkArguments.PrepareTrackingPush(options);
            var credentials = options.Credentials ?? _context.DefaultCredentials;
            var progress = options.Progress;

            using var lease = await _context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            var target = await TrackingTargetResolver.ResolveAsync(lease, local, remoteName, cancellationToken).ConfigureAwait(false);
            await lease.Context.RunExclusiveAsync(buildPush(target), credentials: credentials, progress: progress,
                target: new CredentialTarget(target.Remote),
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Pulls the configured upstream of the current local branch.</summary>
        public async Task<MergeResult> PullCurrentBranchAsync(Signature? merger = null, PullOptions? options = null, CancellationToken cancellationToken = default)
        {
            options ??= new PullOptions();
            var buildPull = NetworkArguments.PrepareTrackingPull(options);
            var credentials = options.Credentials ?? _context.DefaultCredentials;

            using var lease = await _context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            var target = await TrackingTargetResolver.ResolveAsync(lease, null, null, cancellationToken).ConfigureAwait(false);
            var command = buildPull(target);
            return await command.RunAsync(lease.Context, cancellationToken, author: merger, committer: merger,
                credentials: credentials, credentialTarget: new CredentialTarget(target.Remote)).ConfigureAwait(false);
        }

        /// <summary>Pulls the configured upstream of the current local branch.</summary>
        public MergeResult PullCurrentBranch(Signature? merger = null, PullOptions? options = null) =>
            SyncRunner.Run(() => PullCurrentBranchAsync(merger, options));

        /// <summary>Lists references available in a remote repository (<c>git ls-remote</c>).</summary>
        public async Task<IReadOnlyDictionary<string, ObjectId>> ListReferencesAsync(
            string remoteOrUrl,
            Credentials.GitCredentials? credentials = null,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(remoteOrUrl, nameof(remoteOrUrl), "Remote or URL cannot be empty.");

            var result = await _context.QueryAsync(
                new[] { "ls-remote", "--", remoteOrUrl },
                credentials: credentials ?? _context.DefaultCredentials,
                target: new CredentialTarget(remoteOrUrl),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return RemoteParser.ParseReferences(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="ListReferencesAsync"/>.</summary>
        public IReadOnlyDictionary<string, ObjectId> ListReferences(
            string remoteOrUrl,
            Credentials.GitCredentials? credentials = null) =>
            SyncRunner.Run(() => ListReferencesAsync(remoteOrUrl, credentials));
    }
}
