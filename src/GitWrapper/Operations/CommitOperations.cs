using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations for creating and querying commits.
    /// </summary>
    public sealed class CommitOperations
    {
        private readonly GitRepositoryContext _context;

        internal CommitOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        public async Task<Commit> CommitAsync(
            string message,
            Signature? author = null,
            Signature? committer = null,
            CommitOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (message == null)
            {
                throw new ArgumentNullException(nameof(message));
            }

            options ??= new CommitOptions();
            var args = new List<string> { "commit", "-F", "-" };

            if (options.AllowEmptyCommit)
            {
                args.Add("--allow-empty");
            }

            if (options.AmendPreviousCommit)
            {
                args.Add("--amend");
            }

            if (!options.PrettifyMessage)
            {
                args.Add("--cleanup=verbatim");
            }

            var env = GitRepositoryContext.BuildSignatureEnv(author, committer);

            await _context.RunAsync(
                args,
                standardInput: message,
                environmentVariables: env.Count > 0 ? env : null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var headCommit = await LookupAsync("HEAD", cancellationToken).ConfigureAwait(false);
            return headCommit ?? throw new InvalidOperationException("Commit succeeded but HEAD could not be resolved.");
        }

        public Commit Commit(
            string message,
            Signature? author = null,
            Signature? committer = null,
            CommitOptions? options = null) =>
            SyncRunner.Run(() => CommitAsync(message, author, committer, options));

        public async Task<IReadOnlyList<Commit>> QueryByAsync(
            LogOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new LogOptions();
            var args = new List<string>
            {
                "log",
                "--format=" + LogParser.FormatString,
                "-z"
            };

            if (options.MaxCount.HasValue)
            {
                args.Add("--max-count=" + options.MaxCount.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (options.Skip.HasValue)
            {
                args.Add("--skip=" + options.Skip.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (options.FirstParentOnly)
            {
                args.Add("--first-parent");
            }

            if (options.Since.HasValue)
            {
                args.Add("--since=" + options.Since.Value.ToString("O"));
            }

            if (options.Until.HasValue)
            {
                args.Add("--until=" + options.Until.Value.ToString("O"));
            }

            if (!string.IsNullOrWhiteSpace(options.AuthorPattern))
            {
                args.Add("--author=" + options.AuthorPattern);
            }

            if (!string.IsNullOrWhiteSpace(options.ExcludeReachableFrom) &&
                !string.IsNullOrWhiteSpace(options.IncludeReachableFrom))
            {
                args.Add($"{options.ExcludeReachableFrom}..{options.IncludeReachableFrom}");
            }
            else if (!string.IsNullOrWhiteSpace(options.IncludeReachableFrom))
            {
                args.Add(options.IncludeReachableFrom!);
            }
            else if (!string.IsNullOrWhiteSpace(options.ExcludeReachableFrom))
            {
                args.Add("^" + options.ExcludeReachableFrom);
                args.Add("HEAD");
            }

            if (options.PathSpec != null && options.PathSpec.Count > 0)
            {
                args.Add("--");
                args.AddRange(options.PathSpec);
            }

            var result = await _context.RunAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            // An unborn repository has no commits yet; return empty list cleanly.
            if (!result.IsSuccess)
            {
                if (result.StandardError.IndexOf("does not have any commits yet", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return Array.Empty<Commit>();
                }

                throw Exceptions.GitExceptionClassifier.Classify(
                    result.ExitCode,
                    result.StandardOutput,
                    result.StandardError,
                    "git " + string.Join(" ", args));
            }

            return LogParser.Parse(result.StandardOutput);
        }

        public IReadOnlyList<Commit> QueryBy(LogOptions? options = null) =>
            SyncRunner.Run(() => QueryByAsync(options));

        public async Task<Commit?> LookupAsync(
            string revisionSpec,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(revisionSpec))
            {
                throw new ArgumentException("Revision spec cannot be empty.", nameof(revisionSpec));
            }

            var result = await _context.RunAsync(
                new[] { "log", "-1", "--format=" + LogParser.FormatString, "-z", revisionSpec },
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                return null;
            }

            var parsed = LogParser.Parse(result.StandardOutput);
            return parsed.Count > 0 ? parsed[0] : null;
        }

        public Commit? Lookup(string revisionSpec) =>
            SyncRunner.Run(() => LookupAsync(revisionSpec));
    }
}
