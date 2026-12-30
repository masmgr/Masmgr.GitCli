using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Operations
{
    // Capture the comparison once so both statistics commands use the same options and pathspecs.
    internal sealed class DiffArguments
    {
        private const int MinRenameSimilarity = 1;
        private const int MaxRenameSimilarity = 100;

        private readonly bool _staged;
        private readonly int? _contextLines;
        private readonly List<string> _common = new List<string>();

        internal DiffArguments(string? fromCommittish, string? toCommittish, DiffOptions? options)
        {
            options ??= new DiffOptions();
            _contextLines = options.ContextLines;
            Guard.NonNegative(_contextLines, nameof(options.ContextLines));
            _staged = options.Staged;
            if (options.IgnoreWhitespace)
            {
                _common.Add("-w");
            }

            AppendRenameDetectionFlags(_common, options);
            AppendDiffFilter(_common, options);
            AppendRevisionArguments(_common, fromCommittish, toCommittish, options.UseMergeBase);

            _common.Add("--");
            if (options.PathSpec is { } paths)
            {
                _common.AddRange(Guard.PathSpecs(paths, nameof(options.PathSpec)));
            }
        }

        internal IReadOnlyList<string> NameStatus() => Build(new List<string> { "diff", "--name-status", "-z" });
        internal IReadOnlyList<string> NumStat() => Build(new List<string> { "diff", "--numstat", "-z" });
        internal IReadOnlyList<string> Raw() => Build(new List<string> { "diff", "--raw", "--no-abbrev", "-z" });
        internal IReadOnlyList<string> NameOnly() => Build(new List<string> { "diff", "--name-only", "-z" });
        internal IReadOnlyList<string> Patch() => Build(new List<string> { "diff", "--patch", "--no-ext-diff", "--no-textconv", "--src-prefix=a/", "--dst-prefix=b/" }, _contextLines);

        private List<string> Build(List<string> args, int? contextLines = null)
        {
            if (_staged)
            {
                args.Add("--cached");
            }
            if (contextLines.HasValue)
            {
                args.Add("-U" + contextLines.Value.ToString(CultureInfo.InvariantCulture));
            }
            args.AddRange(_common);
            return args;
        }

        private static void AppendDiffFilter(List<string> args, DiffOptions options)
        {
            var kinds = options.ChangeKinds;
            var rawFilter = options.DiffFilter;
            if (rawFilter != null)
            {
                if (kinds != DiffFilter.None)
                {
                    throw new ArgumentException("Specify either DiffFilter or ChangeKinds.", nameof(options));
                }

                args.Add("--diff-filter=" + Guard.NotNullOrWhiteSpace(rawFilter, nameof(options.DiffFilter)));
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
            var threshold = options.RenameSimilarityThreshold;
            if (threshold is < MinRenameSimilarity or > MaxRenameSimilarity)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    threshold,
                    $"RenameSimilarityThreshold must be between {MinRenameSimilarity} and {MaxRenameSimilarity}.");
            }

            var mode = options.RenameDetection;
            switch (mode)
            {
                case RenameDetectionMode.Default:
                    return;
                case RenameDetectionMode.Disabled:
                    args.Add("--no-renames");
                    return;
                case RenameDetectionMode.Renames:
                case RenameDetectionMode.Copies:
                    var flag = mode == RenameDetectionMode.Renames ? "-M" : "-C";
                    args.Add(threshold.HasValue ? flag + threshold.Value.ToString(CultureInfo.InvariantCulture) + "%" : flag);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(options), mode, "Invalid rename detection mode.");
            }
        }

        private static void AppendRevisionArguments(
            List<string> args,
            string? fromCommittish,
            string? toCommittish,
            bool useMergeBase)
        {
            var from = Guard.OptionalOperand(fromCommittish, nameof(fromCommittish));
            var to = Guard.OptionalOperand(toCommittish, nameof(toCommittish));
            if (useMergeBase && from != null && to != null)
            {
                args.Add($"{from}...{to}");
                return;
            }

            if (from != null)
            {
                args.Add(from);
            }

            if (to != null)
            {
                args.Add(to);
            }
        }
    }
}
