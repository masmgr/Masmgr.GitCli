using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations for creating and querying commits.
    /// </summary>
    public sealed class CommitOperations : ICommitOperations
    {
        private readonly GitRepositoryContext _context;

        internal CommitOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        /// <summary>Creates a new commit from staged changes (<c>git commit -F -</c>).</summary>
        public async Task<Commit> CommitAsync(
            string message,
            Signature? author = null,
            Signature? committer = null,
            CommitOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNull(message, nameof(message));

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

            using var lease = await _context.LockAsync(true, cancellationToken).ConfigureAwait(false);
            await lease.Context.RunAsync(
                args,
                standardInput: message,
                environmentVariables: env.Count > 0 ? env : null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var headCommit = await ReadCommitAsync(lease.Context, "HEAD", cancellationToken).ConfigureAwait(false);
            return headCommit ?? throw new InvalidOperationException("Commit succeeded but HEAD could not be resolved.");
        }

        /// <summary>Synchronous wrapper for <see cref="CommitAsync"/>.</summary>
        public Commit Commit(
            string message,
            Signature? author = null,
            Signature? committer = null,
            CommitOptions? options = null) =>
            SyncRunner.Run(() => CommitAsync(message, author, committer, options));

        /// <summary>Gets up to the specified number of commits from HEAD, newest first.</summary>
        public Task<IReadOnlyList<Commit>> GetRecentAsync(int count, CancellationToken cancellationToken = default)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "Count must be non-negative.");
            }

            return QueryByAsync(new LogOptions { MaxCount = count }, cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="GetRecentAsync"/>.</summary>
        public IReadOnlyList<Commit> GetRecent(int count) => SyncRunner.Run(() => GetRecentAsync(count));

        /// <summary>Gets commits reachable from the end revision but not from the start revision (<c>from..to</c>).</summary>
        public Task<IReadOnlyList<Commit>> GetRangeAsync(string from, string to, CancellationToken cancellationToken = default) =>
            QueryByAsync(new LogOptions
            {
                ExcludeReachableFrom = Guard.Operand(from, nameof(from)),
                IncludeReachableFrom = Guard.Operand(to, nameof(to))
            }, cancellationToken);

        /// <summary>Synchronous wrapper for <see cref="GetRangeAsync"/>.</summary>
        public IReadOnlyList<Commit> GetRange(string from, string to) => SyncRunner.Run(() => GetRangeAsync(from, to));

        /// <summary>Gets history at a literal repository-relative path without following renames.</summary>
        public Task<IReadOnlyList<Commit>> GetFileHistoryAsync(string filePath, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(filePath, nameof(filePath));
            return QueryByAsync(new LogOptions { PathSpec = new[] { ":(literal)" + filePath } }, cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="GetFileHistoryAsync"/>.</summary>
        public IReadOnlyList<Commit> GetFileHistory(string filePath) => SyncRunner.Run(() => GetFileHistoryAsync(filePath));

        /// <summary>Queries commit history matching the specified <see cref="LogOptions"/>.</summary>
        public async Task<IReadOnlyList<Commit>> QueryByAsync(
            LogOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            return LogParser.ParseWire(await ReadLogAsync(options, LogParser.WireFormat, cancellationToken).ConfigureAwait(false));
        }

        /// <summary>Queries commit IDs, subjects and author information without loading bodies.</summary>
        public async Task<IReadOnlyList<CommitSummary>> QuerySummariesAsync(LogOptions? options = null, CancellationToken cancellationToken = default) =>
            LogParser.ParseSummaries(await ReadLogAsync(options, LogParser.SummaryFormat, cancellationToken).ConfigureAwait(false));

        /// <summary>Synchronous wrapper for <see cref="QuerySummariesAsync"/>.</summary>
        public IReadOnlyList<CommitSummary> QuerySummaries(LogOptions? options = null) =>
            SyncRunner.Run(() => QuerySummariesAsync(options));

        private async Task<string> ReadLogAsync(LogOptions? options, string format, CancellationToken cancellationToken)
        {
            var args = BuildLogArgs(options ?? new LogOptions(), format);

            var result = await _context.RunAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            // An unborn repository has no commits yet; return empty list cleanly.
            if (!result.IsSuccess)
            {
                if (result.StandardError.IndexOf("does not have any commits yet", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return string.Empty;
                }

                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            return result.StandardOutput;
        }

        private static List<string> BuildLogArgs(
            LogOptions options,
            string? formatString = null,
            bool useNullDelimiter = true)
        {
            var args = new List<string>
            {
                "log",
                "--format=" + (formatString ?? LogParser.WireFormat)
            };

            if (useNullDelimiter)
            {
                args.Add("-z");
            }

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

            if (!string.IsNullOrWhiteSpace(options.IncludeReachableFrom))
            {
                Guard.Operand(options.IncludeReachableFrom, nameof(options.IncludeReachableFrom));
            }
            if (!string.IsNullOrWhiteSpace(options.ExcludeReachableFrom))
            {
                Guard.Operand(options.ExcludeReachableFrom, nameof(options.ExcludeReachableFrom));
            }
            AppendRevisionRange(args, options);

            args.Add("--");
            if (options.PathSpec != null && options.PathSpec.Count > 0)
            {
                args.AddRange(options.PathSpec);
            }

            return args;
        }

        private static void AppendRevisionRange(List<string> args, LogOptions options)
        {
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
        }

        /// <summary>Synchronous wrapper for <see cref="QueryByAsync"/>.</summary>
        public IReadOnlyList<Commit> QueryBy(LogOptions? options = null) =>
            SyncRunner.Run(() => QueryByAsync(options));

        /// <summary>
        /// Streams commits lazily one by one using <see cref="IAsyncEnumerable{T}"/> without buffering the entire history in memory.
        /// Disposing the enumerator or cancelling <paramref name="cancellationToken"/> terminates the underlying <c>git log</c> process.
        /// </summary>
        public async IAsyncEnumerable<Commit> StreamAsync(
            LogOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var args = BuildLogArgs(
                options ?? new LogOptions(),
                formatString: LogParser.WireFormat + "%n%x00",
                useNullDelimiter: false);

            var recordBuilder = new StringBuilder();
            var lines = _context.StreamLinesAsync(args, cancellationToken: cancellationToken).GetAsyncEnumerator(cancellationToken);
            await using var scope = lines.ConfigureAwait(false);
            while (await MoveNextLogLineAsync(lines).ConfigureAwait(false))
            {
                var line = lines.Current;
                if (line == "\0")
                {
                    var commits = LogParser.ParseWire(recordBuilder.ToString());
                    recordBuilder.Clear();
                    if (commits.Count == 1)
                    {
                        yield return commits[0];
                    }
                }
                else
                {
                    if (recordBuilder.Length > 0)
                    {
                        recordBuilder.Append('\n');
                    }

                    recordBuilder.Append(line);
                }
            }
        }

        private static async Task<bool> MoveNextLogLineAsync(IAsyncEnumerator<string> lines)
        {
            try
            {
                return await lines.MoveNextAsync().ConfigureAwait(false);
            }
            catch (GitException ex) when (ex.StandardError.IndexOf("does not have any commits yet", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }
        }

        /// <summary>Looks up a single commit. Missing commits and revision sets return null.</summary>
        public async Task<Commit?> LookupAsync(
            string revisionSpec,
            CancellationToken cancellationToken = default)
        {
            var id = await ResolveIdAsync(revisionSpec, cancellationToken).ConfigureAwait(false);
            return id == null ? null : await ReadCommitAsync(_context, id.Sha, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<Commit?> ReadCommitAsync(GitRepositoryContext context, string revision, CancellationToken cancellationToken)
        {
            var args = new[] { "log", "-1", "--format=" + LogParser.WireFormat, "-z", revision, "--" };
            var result = await context.RunAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            var parsed = LogParser.ParseWire(result.StandardOutput);
            return parsed.Count > 0 ? parsed[0] : null;
        }

        /// <summary>Synchronous wrapper for <see cref="LookupAsync"/>.</summary>
        public Commit? Lookup(string revisionSpec) =>
            SyncRunner.Run(() => LookupAsync(revisionSpec));

        /// <summary>
        /// Resolves a single commit ID, including annotated tags. Missing commits and revision sets return null.
        /// </summary>
        public async Task<ObjectId?> ResolveIdAsync(
            string revisionSpec,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");

            cancellationToken.ThrowIfCancellationRequested();
            // rev-parse can report success with a negated ID for an exclusion.
            if (revisionSpec.StartsWith("^", StringComparison.Ordinal))
            {
                return null;
            }

            var args = new[] { "rev-parse", "--verify", "--quiet", revisionSpec + "^{commit}" };
            var result = await _context.RunAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.ExitCode == 1 && string.IsNullOrWhiteSpace(result.StandardError))
            {
                return null;
            }

            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            return ObjectId.TryParse(result.StandardOutput.Trim(), out var id)
                ? id
                : throw new System.IO.InvalidDataException("Git returned an invalid commit ID.");
        }

        /// <summary>Synchronous wrapper for <see cref="ResolveIdAsync"/>.</summary>
        public ObjectId? ResolveId(string revisionSpec) =>
            SyncRunner.Run(() => ResolveIdAsync(revisionSpec));
    }
}
