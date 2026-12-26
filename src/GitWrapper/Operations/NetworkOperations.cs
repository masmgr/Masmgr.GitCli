using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations for interacting with remote repositories (fetch, pull, push, ls-remote).
    /// </summary>
    public sealed class NetworkOperations
    {
        private readonly GitRepositoryContext _context;

        /// <summary>Gets remote management operations.</summary>
        public RemoteOperations Remotes { get; }

        internal NetworkOperations(GitRepositoryContext context, RemoteOperations remotes)
        {
            _context = context;
            Remotes = remotes;
        }

        /// <summary>Fetches refs and objects from a remote repository (<c>git fetch</c>).</summary>
        public Task FetchAsync(
            string? remoteName = "origin",
            FetchOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new FetchOptions();
            var args = new List<string> { "fetch" };

            if (options.Prune)
            {
                args.Add("--prune");
            }

            if (options.FetchTags)
            {
                args.Add("--tags");
            }

            if (options.Depth.HasValue)
            {
                args.Add("--depth=" + options.Depth.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (options.Progress != null)
            {
                args.Add("--progress");
            }

            if (options.AllRemotes)
            {
                args.Add("--all");
            }
            else if (!string.IsNullOrWhiteSpace(remoteName))
            {
                args.Add("--");
                args.Add(remoteName!);
                if (options.RefSpecs != null)
                {
                    args.AddRange(options.RefSpecs);
                }
            }

            return _context.RunAsync(
                args,
                credentials: options.Credentials ?? _context.DefaultCredentials,
                progress: options.Progress,
                cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="FetchAsync"/>.</summary>
        public void Fetch(string? remoteName = "origin", FetchOptions? options = null) =>
            SyncRunner.Run(() => FetchAsync(remoteName, options));

        /// <summary>Fetches from and integrates with a remote repository (<c>git pull</c>).</summary>
        public async Task<MergeResult> PullAsync(
            string? remoteName = null,
            string? branchName = null,
            Signature? merger = null,
            PullOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new PullOptions();
            var args = new List<string> { "pull" };

            if (options.Rebase)
            {
                args.Add("--rebase");
            }

            if (options.Prune)
            {
                args.Add("--prune");
            }

            GitRepositoryContext.AppendFastForwardStrategy(args, options.FastForwardStrategy);

            if (!string.IsNullOrWhiteSpace(remoteName))
            {
                args.Add("--");
                args.Add(remoteName!);
                if (!string.IsNullOrWhiteSpace(branchName))
                {
                    args.Add(branchName!);
                }
            }

            var previousHead = await MergeResultInterpreter.ResolveAsync(_context, "HEAD", cancellationToken).ConfigureAwait(false);
            var env = GitRepositoryContext.BuildSignatureEnv(merger, merger);

            var result = await _context.RunAsync(
                args,
                environmentVariables: env.Count > 0 ? env : null,
                credentials: options.Credentials ?? _context.DefaultCredentials,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await MergeResultInterpreter
                .InterpretAsync(_context, result, args, cancellationToken, previousHead)
                .ConfigureAwait(false);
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
            Guard.NotNullOrWhiteSpace(remoteName, nameof(remoteName), "Remote name cannot be empty.");

            options ??= new PushOptions();
            var args = new List<string> { "push" };

            if (options.Force)
            {
                args.Add("--force");
            }
            else if (options.ForceWithLease)
            {
                args.Add("--force-with-lease");
            }

            if (options.SetUpstream)
            {
                args.Add("--set-upstream");
            }

            if (options.PushTags)
            {
                args.Add("--tags");
            }

            if (options.Delete)
            {
                args.Add("--delete");
            }

            if (options.Progress != null)
            {
                args.Add("--progress");
            }

            args.Add("--");
            args.Add(remoteName);
            if (!string.IsNullOrWhiteSpace(refSpec))
            {
                args.Add(refSpec!);
            }

            return _context.RunAsync(
                args,
                credentials: options.Credentials ?? _context.DefaultCredentials,
                progress: options.Progress,
                cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="PushAsync"/>.</summary>
        public void Push(string remoteName = "origin", string? refSpec = null, PushOptions? options = null) =>
            SyncRunner.Run(() => PushAsync(remoteName, refSpec, options));

        /// <summary>Lists references available in a remote repository (<c>git ls-remote</c>).</summary>
        public async Task<IReadOnlyDictionary<string, ObjectId>> ListReferencesAsync(
            string remoteOrUrl,
            Credentials.GitCredentials? credentials = null,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(remoteOrUrl, nameof(remoteOrUrl), "Remote or URL cannot be empty.");

            var result = await _context.RunAsync(
                new[] { "ls-remote", "--", remoteOrUrl },
                credentials: credentials ?? _context.DefaultCredentials,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var refs = new Dictionary<string, ObjectId>(StringComparer.Ordinal);
            var lines = result.StandardOutput.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var tabIndex = line.IndexOf('\t');
                if (tabIndex <= 0)
                {
                    continue;
                }

                var sha = line.Substring(0, tabIndex).Trim();
                var refName = line.Substring(tabIndex + 1).Trim();
                if (ObjectId.TryParse(sha, out var id) && id != null)
                {
                    refs[refName] = id;
                }
            }

            return refs;
        }

        /// <summary>Synchronous wrapper for <see cref="ListReferencesAsync"/>.</summary>
        public IReadOnlyDictionary<string, ObjectId> ListReferences(
            string remoteOrUrl,
            Credentials.GitCredentials? credentials = null) =>
            SyncRunner.Run(() => ListReferencesAsync(remoteOrUrl, credentials));
    }
}
