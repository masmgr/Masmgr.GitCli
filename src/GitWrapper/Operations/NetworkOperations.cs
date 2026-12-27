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

        /// <summary>Fetches refs and objects. Pass a null remote when fetching all remotes.</summary>
        public Task FetchAsync(
            string? remoteName = "origin",
            FetchOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new FetchOptions();
            ValidateFetch(remoteName, options);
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

        /// <summary>Pulls from the configured upstream or an explicit remote. A branch requires a remote.</summary>
        public async Task<MergeResult> PullAsync(
            string? remoteName = null,
            string? branchName = null,
            Signature? merger = null,
            PullOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new PullOptions();
            ValidatePull(remoteName, branchName, options);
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
            ValidatePush(refSpec, options);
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

        private static void ValidateFetch(string? remoteName, FetchOptions options)
        {
            if (remoteName != null)
            {
                Guard.NotNullOrWhiteSpace(remoteName, nameof(remoteName));
                if (options.AllRemotes)
                {
                    throw new ArgumentException("Pass remoteName: null when fetching all remotes.", nameof(remoteName));
                }
            }

            if (options.Depth <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), options.Depth, "Fetch depth must be positive.");
            }

            if (options.RefSpecs != null && options.RefSpecs.Count > 0)
            {
                if (remoteName == null)
                {
                    throw new ArgumentException("Fetch refspecs require a single explicit remote.", nameof(remoteName));
                }

                foreach (var spec in options.RefSpecs)
                {
                    Guard.NotNullOrWhiteSpace(spec, nameof(options), "Fetch refspecs cannot be blank.");
                }
            }
        }

        private static void ValidatePull(string? remoteName, string? branchName, PullOptions options)
        {
            if (remoteName != null || branchName != null)
            {
                Guard.NotNullOrWhiteSpace(remoteName, nameof(remoteName), "Specify a remote when pulling a branch.");
            }

            if (branchName != null)
            {
                Guard.NotNullOrWhiteSpace(branchName, nameof(branchName));
            }

            if (options.FastForwardStrategy is not (FastForwardStrategy.Default or FastForwardStrategy.FastForwardOnly or FastForwardStrategy.NoFastForward))
            {
                throw new ArgumentOutOfRangeException(nameof(options), options.FastForwardStrategy, "Invalid fast-forward strategy.");
            }

            if (options.Rebase && options.FastForwardStrategy == FastForwardStrategy.FastForwardOnly)
            {
                throw new ArgumentException("Fast-forward-only prevents rebasing a diverged branch.", nameof(options));
            }
        }

        private static void ValidatePush(string? refSpec, PushOptions options)
        {
            if (refSpec != null)
            {
                Guard.NotNullOrWhiteSpace(refSpec, nameof(refSpec));
            }

            if (options.Force && options.ForceWithLease)
            {
                throw new ArgumentException("Choose either Force or ForceWithLease.", nameof(options));
            }

            if (options.Delete)
            {
                Guard.NotNullOrWhiteSpace(refSpec, nameof(refSpec), "Deletion requires a target ref.");
                if (options.PushTags || options.SetUpstream || refSpec!.IndexOf(':') >= 0)
                {
                    throw new ArgumentException("Delete requires a single target without PushTags or SetUpstream.", nameof(options));
                }
            }
        }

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
