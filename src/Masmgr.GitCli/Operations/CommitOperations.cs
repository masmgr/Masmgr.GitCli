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

            var env = SignatureEnvironment.Create(author, committer);

            using var lease = await _context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            await lease.Context.RunExclusiveAsync(
                args,
                standardInput: message,
                environmentVariables: env,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var headCommit = await ReadHeadCommitAsync(lease.Context, cancellationToken).ConfigureAwait(false);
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
            Guard.NonNegative(count, nameof(count));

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
            Guard.FilePath(filePath, nameof(filePath));
            return CommitLogReader.ReadFileHistoryAsync(_context, filePath, cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="GetFileHistoryAsync"/>.</summary>
        public IReadOnlyList<Commit> GetFileHistory(string filePath) => SyncRunner.Run(() => GetFileHistoryAsync(filePath));

        /// <summary>Queries commit history matching the specified <see cref="LogOptions"/>.</summary>
        public async Task<IReadOnlyList<Commit>> QueryByAsync(
            LogOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            return LogParser.ParseWire(await CommitLogReader.ReadAsync(_context, options, LogParser.WireFormat, cancellationToken).ConfigureAwait(false));
        }

        /// <summary>Queries commit IDs, subjects and author information without loading bodies.</summary>
        public async Task<IReadOnlyList<CommitSummary>> QuerySummariesAsync(LogOptions? options = null, CancellationToken cancellationToken = default) =>
            LogParser.ParseSummaries(await CommitLogReader.ReadAsync(_context, options, LogParser.SummaryFormat, cancellationToken).ConfigureAwait(false));

        /// <summary>Synchronous wrapper for <see cref="QuerySummariesAsync"/>.</summary>
        public IReadOnlyList<CommitSummary> QuerySummaries(LogOptions? options = null) =>
            SyncRunner.Run(() => QuerySummariesAsync(options));

        /// <summary>Synchronous wrapper for <see cref="QueryByAsync"/>.</summary>
        public IReadOnlyList<Commit> QueryBy(LogOptions? options = null) =>
            SyncRunner.Run(() => QueryByAsync(options));

        /// <summary>
        /// Streams commits lazily one by one using <see cref="IAsyncEnumerable{T}"/> without buffering the entire history in memory.
        /// Preserves message line endings, including a missing final newline, as in <see cref="QueryByAsync"/>.
        /// Disposing the enumerator or cancelling <paramref name="cancellationToken"/> terminates the underlying <c>git log</c> process.
        /// </summary>
        public IAsyncEnumerable<Commit> StreamAsync(
            LogOptions? options = null,
            CancellationToken cancellationToken = default) =>
            CommitLogReader.StreamAsync(_context, options, cancellationToken);

        /// <summary>Looks up a single commit. Missing commits and revision sets return null.</summary>
        /// <exception cref="System.IO.InvalidDataException">Git returned malformed data or a different commit.</exception>
        public async Task<Commit?> LookupAsync(
            string revisionSpec,
            CancellationToken cancellationToken = default)
        {
            if (!IsLookupCandidate(revisionSpec, cancellationToken))
            {
                return null;
            }

            using var lease = await _context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var id = await RevisionResolver.ResolveCommitAsync(lease.Context, revisionSpec, cancellationToken).ConfigureAwait(false);
            return id == null ? null : await ReadCommitAsync(lease.Context, id, cancellationToken).ConfigureAwait(false);
        }

        internal async Task<Commit?> GetHeadCommitAsync(CancellationToken cancellationToken)
        {
            using var lease = await _context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            return await ReadHeadCommitAsync(lease.Context, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<Commit?> ReadHeadCommitAsync(GitRepositoryContext context, CancellationToken cancellationToken)
        {
            var id = await RevisionResolver.ResolveHeadTipAsync(context, cancellationToken, dereference: true).ConfigureAwait(false);
            return id == null ? null : await ReadCommitAsync(context, id, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<Commit> ReadCommitAsync(GitRepositoryContext context, ObjectId id, CancellationToken cancellationToken)
        {
            var args = new[] { "log", "-1", "--no-show-signature", "--format=" + LogParser.WireFormat, "-z", id.Sha + "^{commit}", "--" };
            var result = await context.QueryAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            return LogParser.ParseSingle(result.StandardOutput, id);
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
            if (!IsLookupCandidate(revisionSpec, cancellationToken))
            {
                return null;
            }

            // A quiet HEAD miss can require symbolic-ref and show-ref to confirm an unborn branch.
            using var lease = await _context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            return await RevisionResolver.ResolveCommitAsync(lease.Context, revisionSpec, cancellationToken).ConfigureAwait(false);
        }

        private static bool IsLookupCandidate(string revisionSpec, CancellationToken cancellationToken)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            cancellationToken.ThrowIfCancellationRequested();
            // rev-parse can report success with a negated ID for an exclusion.
            return !revisionSpec.StartsWith("^", StringComparison.Ordinal);
        }

        /// <summary>Synchronous wrapper for <see cref="ResolveIdAsync"/>.</summary>
        public ObjectId? ResolveId(string revisionSpec) =>
            SyncRunner.Run(() => ResolveIdAsync(revisionSpec));
    }
}
