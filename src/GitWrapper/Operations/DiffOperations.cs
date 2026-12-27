using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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
    /// Operations for computing file changes, file name lists, line statistics, and unified diff patches.
    /// </summary>
    public sealed class DiffOperations : IDiffOperations
    {
        private const int MinRenameSimilarity = 1;
        private const int MaxRenameSimilarity = 100;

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
            var nameStatusArgs = BuildBaseDiffArgs(fromCommittish, toCommittish, options, "--name-status", "-z");
            var numStatArgs = BuildBaseDiffArgs(fromCommittish, toCommittish, options, "--numstat", "-z");

            using var lease = await _context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var nameStatusResult = await lease.Context.QueryAsync(nameStatusArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
            var numStatResult = await lease.Context.QueryAsync(numStatArgs, cancellationToken: cancellationToken).ConfigureAwait(false);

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
            var args = BuildBaseDiffArgs(fromCommittish, toCommittish, options, "--raw", "--no-abbrev", "-z");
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
            var args = BuildBaseDiffArgs(fromCommittish, toCommittish, options, "--name-status", "-z");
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
            var args = BuildBaseDiffArgs(fromCommittish, toCommittish, options, "--name-only", "-z");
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
            var args = BuildBaseDiffArgs(fromCommittish, toCommittish, options, "--patch");
            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.StandardOutput;
        }

        /// <summary>Synchronous wrapper for <see cref="ComparePatchAsync"/>.</summary>
        public string ComparePatch(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null) =>
            SyncRunner.Run(() => ComparePatchAsync(fromCommittish, toCommittish, options));

        private static List<string> BuildBaseDiffArgs(
            string? fromCommittish,
            string? toCommittish,
            DiffOptions? options,
            params string[] formatFlags)
        {
            options ??= new DiffOptions();
            Guard.NonNegative(options.ContextLines, nameof(options.ContextLines));
            var args = new List<string> { "diff" };
            args.AddRange(formatFlags);

            if (options.Staged)
            {
                args.Add("--cached");
            }

            if (options.ContextLines.HasValue && formatFlags[0] == "--patch")
            {
                args.Add("-U" + options.ContextLines.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (options.IgnoreWhitespace)
            {
                args.Add("-w");
            }

            AppendRenameDetectionFlags(args, options);

            AppendDiffFilter(args, options);

            AppendRevisionArguments(args, fromCommittish, toCommittish, options.UseMergeBase);

            args.Add("--");
            if (options.PathSpec != null && options.PathSpec.Count > 0)
            {
                args.AddRange(Guard.Paths(options.PathSpec, nameof(options.PathSpec)));
            }

            return args;
        }

        private static void AppendDiffFilter(List<string> args, DiffOptions options)
        {
            var kinds = options.ChangeKinds;
            if (!string.IsNullOrWhiteSpace(options.DiffFilter))
            {
                if (kinds != DiffFilter.None)
                {
                    throw new ArgumentException("Specify either DiffFilter or ChangeKinds.", nameof(options));
                }

                args.Add("--diff-filter=" + options.DiffFilter);
                return;
            }

            if (kinds == DiffFilter.None)
            {
                return;
            }

            // Each letter corresponds to one bit of DiffFilter, starting with Added.
            const string codes = "ACDMRTUXB";
            if ((uint)kinds >= (1u << codes.Length))
            {
                throw new ArgumentOutOfRangeException(nameof(options), kinds, "Invalid change types.");
            }

            var filter = new StringBuilder("--diff-filter=");
            for (var i = 0; i < codes.Length; i++)
            {
                if (((int)kinds & (1 << i)) != 0)
                {
                    filter.Append(codes[i]);
                }
            }

            args.Add(filter.ToString());
        }

        private static void AppendRenameDetectionFlags(List<string> args, DiffOptions options)
        {
            if (options.RenameSimilarityThreshold.HasValue &&
                (options.RenameSimilarityThreshold.Value < MinRenameSimilarity ||
                 options.RenameSimilarityThreshold.Value > MaxRenameSimilarity))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    options.RenameSimilarityThreshold.Value,
                    $"RenameSimilarityThreshold must be between {MinRenameSimilarity} and {MaxRenameSimilarity}.");
            }

            switch (options.RenameDetection)
            {
                case RenameDetectionMode.Default:
                    break;
                case RenameDetectionMode.Disabled:
                    args.Add("--no-renames");
                    break;
                case RenameDetectionMode.Renames:
                    args.Add(options.RenameSimilarityThreshold.HasValue
                        ? $"-M{options.RenameSimilarityThreshold.Value.ToString(CultureInfo.InvariantCulture)}%"
                        : "-M");
                    break;
                case RenameDetectionMode.Copies:
                    args.Add(options.RenameSimilarityThreshold.HasValue
                        ? $"-C{options.RenameSimilarityThreshold.Value.ToString(CultureInfo.InvariantCulture)}%"
                        : "-C");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(options), options.RenameDetection, "Invalid rename detection mode.");
            }
        }

        private static void AppendRevisionArguments(
            List<string> args,
            string? fromCommittish,
            string? toCommittish,
            bool useMergeBase)
        {
            var hasFrom = !string.IsNullOrWhiteSpace(fromCommittish);
            var hasTo = !string.IsNullOrWhiteSpace(toCommittish);

            if (!string.IsNullOrWhiteSpace(fromCommittish))
            {
                Guard.Operand(fromCommittish, nameof(fromCommittish));
            }
            if (!string.IsNullOrWhiteSpace(toCommittish))
            {
                Guard.Operand(toCommittish, nameof(toCommittish));
            }
            if (useMergeBase && hasFrom && hasTo)
            {
                args.Add($"{fromCommittish}...{toCommittish}");
                return;
            }

            if (hasFrom)
            {
                args.Add(fromCommittish!);
            }

            if (hasTo)
            {
                args.Add(toCommittish!);
            }
        }
    }
}
