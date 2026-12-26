using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations for interacting with remote repositories (fetch, pull, push, ls-remote).
    /// </summary>
    public sealed class NetworkOperations
    {
        private static readonly char[] LineSeparators = { '\r', '\n' };
        private static readonly char[] NullSeparator = { '\0' };
        private static readonly string[] ConflictedDiffArgs = { "diff", "--name-only", "--diff-filter=U", "-z" };
        private static readonly string[] VerifyHeadArgs = { "rev-parse", "--verify", "HEAD" };

        private readonly GitRepositoryContext _context;

        public RemoteOperations Remotes { get; }

        internal NetworkOperations(GitRepositoryContext context, RemoteOperations remotes)
        {
            _context = context;
            Remotes = remotes;
        }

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

            if (options.AllRemotes)
            {
                args.Add("--all");
            }
            else if (!string.IsNullOrWhiteSpace(remoteName))
            {
                args.Add(remoteName!);
                if (options.RefSpecs != null)
                {
                    args.AddRange(options.RefSpecs);
                }
            }

            return _context.RunAsync(
                args,
                credentials: options.Credentials,
                cancellationToken: cancellationToken);
        }

        public void Fetch(string? remoteName = "origin", FetchOptions? options = null) =>
            SyncRunner.Run(() => FetchAsync(remoteName, options));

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

            switch (options.FastForwardStrategy)
            {
                case FastForwardStrategy.FastForwardOnly:
                    args.Add("--ff-only");
                    break;
                case FastForwardStrategy.NoFastForward:
                    args.Add("--no-ff");
                    break;
            }

            if (!string.IsNullOrWhiteSpace(remoteName))
            {
                args.Add(remoteName!);
                if (!string.IsNullOrWhiteSpace(branchName))
                {
                    args.Add(branchName!);
                }
            }

            var env = GitRepositoryContext.BuildSignatureEnv(merger, merger);

            var result = await _context.RunAsync(
                args,
                environmentVariables: env.Count > 0 ? env : null,
                credentials: options.Credentials,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await InterpretMergeOrPullResultAsync(result, args, cancellationToken).ConfigureAwait(false);
        }

        public MergeResult Pull(
            string? remoteName = null,
            string? branchName = null,
            Signature? merger = null,
            PullOptions? options = null) =>
            SyncRunner.Run(() => PullAsync(remoteName, branchName, merger, options));

        public Task PushAsync(
            string remoteName = "origin",
            string? refSpec = null,
            PushOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(remoteName))
            {
                throw new ArgumentException("Remote name cannot be empty.", nameof(remoteName));
            }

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

            args.Add(remoteName);
            if (!string.IsNullOrWhiteSpace(refSpec))
            {
                args.Add(refSpec!);
            }

            return _context.RunAsync(
                args,
                credentials: options.Credentials,
                cancellationToken: cancellationToken);
        }

        public void Push(string remoteName = "origin", string? refSpec = null, PushOptions? options = null) =>
            SyncRunner.Run(() => PushAsync(remoteName, refSpec, options));

        public async Task<IReadOnlyDictionary<string, ObjectId>> ListReferencesAsync(
            string remoteOrUrl,
            Credentials.GitCredentials? credentials = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(remoteOrUrl))
            {
                throw new ArgumentException("Remote or URL cannot be empty.", nameof(remoteOrUrl));
            }

            var result = await _context.RunAsync(
                new[] { "ls-remote", "--", remoteOrUrl },
                credentials: credentials,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var refs = new Dictionary<string, ObjectId>(StringComparer.Ordinal);
            var lines = result.StandardOutput.Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries);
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

        public IReadOnlyDictionary<string, ObjectId> ListReferences(
            string remoteOrUrl,
            Credentials.GitCredentials? credentials = null) =>
            SyncRunner.Run(() => ListReferencesAsync(remoteOrUrl, credentials));

        internal async Task<MergeResult> InterpretMergeOrPullResultAsync(
            GitCommandResult result,
            IReadOnlyList<string> args,
            CancellationToken cancellationToken)
        {
            var combined = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput
                : result.StandardOutput + "\n" + result.StandardError;

            if (!result.IsSuccess)
            {
                var conflicts = await GetConflictedFilesAsync(cancellationToken).ConfigureAwait(false);
                if (conflicts.Count > 0 ||
                    combined.IndexOf("CONFLICT (", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new MergeResult(MergeStatus.Conflicts, null, conflicts, combined);
                }

                throw GitExceptionClassifier.Classify(
                    result.ExitCode,
                    result.StandardOutput,
                    result.StandardError,
                    "git " + string.Join(" ", args));
            }

            var headId = await TryGetHeadIdAsync(cancellationToken).ConfigureAwait(false);

            if (combined.IndexOf("Already up to date", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("Already up-to-date", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new MergeResult(MergeStatus.UpToDate, headId, null, combined);
            }

            if (combined.IndexOf("Fast-forward", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new MergeResult(MergeStatus.FastForward, headId, null, combined);
            }

            return new MergeResult(MergeStatus.NonFastForward, headId, null, combined);
        }

        private async Task<IReadOnlyList<string>> GetConflictedFilesAsync(CancellationToken cancellationToken)
        {
            var diffResult = await _context.RunAsync(
                ConflictedDiffArgs,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!diffResult.IsSuccess || string.IsNullOrEmpty(diffResult.StandardOutput))
            {
                return Array.Empty<string>();
            }

            return diffResult.StandardOutput.Split(NullSeparator, StringSplitOptions.RemoveEmptyEntries);
        }

        private async Task<ObjectId?> TryGetHeadIdAsync(CancellationToken cancellationToken)
        {
            var revResult = await _context.RunAsync(
                VerifyHeadArgs,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (revResult.IsSuccess && ObjectId.TryParse(revResult.StandardOutput.Trim(), out var id))
            {
                return id;
            }

            return null;
        }
    }
}
