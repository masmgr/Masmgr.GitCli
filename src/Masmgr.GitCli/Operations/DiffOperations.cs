using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    /// <summary>
    /// Operations for computing file changes, file name lists, line statistics, and unified diff patches.
    /// </summary>
    public sealed class DiffOperations : IDiffOperations
    {
        private readonly GitRepositoryContext _context;

        internal DiffOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        /// <summary>
        /// Computes file changes and line addition/deletion statistics (runs --name-status and --numstat).
        /// For large diffs where line counts are unnecessary, prefer <see cref="CompareFileChangesAsync"/> or <see cref="CompareFileNamesAsync"/>.
        /// </summary>
        public async Task<PatchStats> CompareAsync(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var args = new DiffArguments(fromCommittish, toCommittish, options);

            using var lease = await _context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var nameStatusResult = await lease.Context.QueryAsync(args.NameStatus(), cancellationToken: cancellationToken).ConfigureAwait(false);
            var numStatResult = await lease.Context.QueryAsync(args.NumStat(), cancellationToken: cancellationToken).ConfigureAwait(false);

            var nameEntries = DiffParser.ParseNameStatusZ(nameStatusResult.StandardOutput);
            var statEntries = DiffParser.ParseNumStatZ(numStatResult.StandardOutput);
            var merged = DiffParser.Merge(nameEntries, statEntries);

            return new PatchStats(merged);
        }

        /// <summary>Synchronous wrapper for <see cref="CompareAsync"/>.</summary>
        public PatchStats Compare(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null) =>
            SyncRunner.Run(() => CompareAsync(fromCommittish, toCommittish, options));

        /// <summary>Returns raw changes with full object IDs, without line counts or binary detection.</summary>
        public async Task<IReadOnlyList<DiffEntry>> CompareRawAsync(
            string? fromCommittish = null, string? toCommittish = null, DiffOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var args = new DiffArguments(fromCommittish, toCommittish, options).Raw();
            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return DiffParser.ParseRawZ(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="CompareRawAsync"/>.</summary>
        public IReadOnlyList<DiffEntry> CompareRaw(string? fromCommittish = null, string? toCommittish = null, DiffOptions? options = null) =>
            SyncRunner.Run(() => CompareRawAsync(fromCommittish, toCommittish, options));

        /// <summary>
        /// Returns changed files and their <see cref="ChangeKind"/> using a single lightweight `git diff --name-status -z` call.
        /// Does not compute line statistics.
        /// </summary>
        public async Task<IReadOnlyList<DiffEntry>> CompareFileChangesAsync(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var args = new DiffArguments(fromCommittish, toCommittish, options).NameStatus();
            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return DiffParser.ParseNameStatusZ(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="CompareFileChangesAsync"/>.</summary>
        public IReadOnlyList<DiffEntry> CompareFileChanges(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null) =>
            SyncRunner.Run(() => CompareFileChangesAsync(fromCommittish, toCommittish, options));

        /// <summary>
        /// Returns only the changed file paths using a single lightweight `git diff --name-only -z` call.
        /// </summary>
        public async Task<IReadOnlyList<string>> CompareFileNamesAsync(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var args = new DiffArguments(fromCommittish, toCommittish, options).NameOnly();
            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(result.StandardOutput))
            {
                return Array.Empty<string>();
            }

            return result.StandardOutput.Split(ParserPrimitives.NullSeparator, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>Synchronous wrapper for <see cref="CompareFileNamesAsync"/>.</summary>
        public IReadOnlyList<string> CompareFileNames(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null) =>
            SyncRunner.Run(() => CompareFileNamesAsync(fromCommittish, toCommittish, options));

        /// <summary>Generates a unified diff patch string (<c>git diff --patch</c>).</summary>
        public async Task<string> ComparePatchAsync(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var args = new DiffArguments(fromCommittish, toCommittish, options).Patch();
            if (options?.PatchEncoding is { } encoding)
            {
                return await _context.DecodeOutputAsync(args, encoding.GetString, cancellationToken).ConfigureAwait(false);
            }
            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.StandardOutput;
        }

        /// <summary>Synchronous wrapper for <see cref="ComparePatchAsync"/>.</summary>
        public string ComparePatch(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null) =>
            SyncRunner.Run(() => ComparePatchAsync(fromCommittish, toCommittish, options));
    }
}
