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
    /// Operations for computing file changes, line statistics, and unified diff patches.
    /// </summary>
    public sealed class DiffOperations
    {
        private readonly GitRepositoryContext _context;

        internal DiffOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        public async Task<PatchStats> CompareAsync(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var nameStatusArgs = BuildBaseDiffArgs(fromCommittish, toCommittish, options, "--name-status", "-z");
            var numStatArgs = BuildBaseDiffArgs(fromCommittish, toCommittish, options, "--numstat", "-z");

            var nameStatusResult = await _context.RunAsync(nameStatusArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
            var numStatResult = await _context.RunAsync(numStatArgs, cancellationToken: cancellationToken).ConfigureAwait(false);

            var nameEntries = DiffParser.ParseNameStatusZ(nameStatusResult.StandardOutput);
            var statEntries = DiffParser.ParseNumStatZ(numStatResult.StandardOutput);
            var merged = DiffParser.Merge(nameEntries, statEntries);

            return new PatchStats(merged);
        }

        public PatchStats Compare(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null) =>
            SyncRunner.Run(() => CompareAsync(fromCommittish, toCommittish, options));

        public async Task<string> ComparePatchAsync(
            string? fromCommittish = null,
            string? toCommittish = null,
            DiffOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var args = BuildBaseDiffArgs(fromCommittish, toCommittish, options, "--patch");
            var result = await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.StandardOutput;
        }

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
            var args = new List<string> { "diff" };
            args.AddRange(formatFlags);

            if (options.Staged)
            {
                args.Add("--cached");
            }

            if (options.ContextLines.HasValue)
            {
                args.Add("-U" + options.ContextLines.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (options.IgnoreWhitespace)
            {
                args.Add("-w");
            }

            if (!string.IsNullOrWhiteSpace(fromCommittish))
            {
                args.Add(fromCommittish!);
            }

            if (!string.IsNullOrWhiteSpace(toCommittish))
            {
                args.Add(toCommittish!);
            }

            if (options.PathSpec != null && options.PathSpec.Count > 0)
            {
                args.Add("--");
                args.AddRange(options.PathSpec);
            }

            return args;
        }
    }
}
