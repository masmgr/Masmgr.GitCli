using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Repository maintenance operations (gc, prune, repack, fsck, count-objects, commit-graph).
    /// </summary>
    public sealed class MaintenanceOperations
    {
        private static readonly string[] VersionArgs = { "--version" };
        private static readonly string[] AutoArgs = { "maintenance", "run", "--auto" };
        private static readonly string[] IndexArgs = { "multi-pack-index", "write" };

        private static readonly string[] CountObjectsArgs = { "count-objects", "-v" };
        private static readonly string[] CommitGraphWriteArgs = { "commit-graph", "write", "--reachable", "--changed-paths" };

        private readonly GitRepositoryContext _context;

        internal MaintenanceOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        /// <summary>Gets the installed Git version without vendor suffixes.</summary>
        public async Task<Version> GetGitVersionAsync(CancellationToken cancellationToken = default)
        {
            var result = await _context.RunAsync(VersionArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
            return ParseVersion(result.StandardOutput) ?? throw new FormatException("Unrecognized Git version.");
        }

        internal static Version? ParseVersion(string output)
        {
            const string prefix = "git version ";
            if (!output.StartsWith(prefix, StringComparison.Ordinal))
            {
                return null;
            }
            int end = prefix.Length;
            int dots = 0;
            while (end < output.Length)
            {
                char c = output[end];
                if (c == '.' && dots < 2)
                {
                    dots++;
                }
                else if (c < '0' || c > '9')
                {
                    break;
                }
                end++;
            }
            return Version.TryParse(output.Substring(prefix.Length, end - prefix.Length), out var version) ? version : null;
        }

        /// <summary>Gets the installed Git version.</summary>
        public Version GetGitVersion() => SyncRunner.Run(() => GetGitVersionAsync());

        /// <summary>Runs maintenance tasks selected by Git's automatic thresholds.</summary>
        public Task RunAutoAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(AutoArgs, cancellationToken: cancellationToken);

        /// <summary>Runs automatic maintenance.</summary>
        public void RunAuto() => SyncRunner.Run(() => RunAutoAsync());

        /// <summary>Writes a multi-pack index for the repository.</summary>
        public Task WriteMultiPackIndexAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(IndexArgs, cancellationToken: cancellationToken);

        /// <summary>Writes a multi-pack index.</summary>
        public void WriteMultiPackIndex() => SyncRunner.Run(() => WriteMultiPackIndexAsync());

        /// <summary>Collects object database storage statistics (<c>git count-objects -v</c>).</summary>
        public async Task<ObjectStorageStats> CountObjectsAsync(CancellationToken cancellationToken = default)
        {
            var result = await _context.RunAsync(CountObjectsArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
            return CountObjectsParser.Parse(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="CountObjectsAsync"/>.</summary>
        public ObjectStorageStats CountObjects() => SyncRunner.Run(() => CountObjectsAsync());

        /// <summary>Runs Git garbage collection (<c>git gc</c>).</summary>
        public Task GcAsync(GcOptions? options = null, CancellationToken cancellationToken = default)
        {
            options ??= new GcOptions();
            var args = new List<string> { "gc" };

            if (options.Auto)
            {
                args.Add("--auto");
            }

            if (options.Aggressive)
            {
                args.Add("--aggressive");
            }

            if (options.NoPrune)
            {
                args.Add("--no-prune");
            }
            else if (!string.IsNullOrWhiteSpace(options.PruneExpire))
            {
                args.Add("--prune=" + options.PruneExpire);
            }

            return _context.RunAsync(args, progress: options.Progress, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="GcAsync"/>.</summary>
        public void Gc(GcOptions? options = null) => SyncRunner.Run(() => GcAsync(options));

        /// <summary>Prunes unreachable loose objects (<c>git prune</c>).</summary>
        public Task PruneAsync(PruneOptions? options = null, CancellationToken cancellationToken = default)
        {
            options ??= new PruneOptions();
            var args = new List<string> { "prune" };

            if (options.DryRun)
            {
                args.Add("--dry-run");
            }

            if (!string.IsNullOrWhiteSpace(options.Expire))
            {
                args.Add("--expire=" + options.Expire);
            }

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="PruneAsync"/>.</summary>
        public void Prune(PruneOptions? options = null) => SyncRunner.Run(() => PruneAsync(options));

        /// <summary>Repacks repository objects into optimized packfiles (<c>git repack</c>).</summary>
        public Task RepackAsync(RepackOptions? options = null, CancellationToken cancellationToken = default)
        {
            options ??= new RepackOptions();
            var args = new List<string> { "repack" };

            if (options.All && !options.Geometric)
            {
                args.Add("-a");
            }

            if (options.DeleteRedundantPacks)
            {
                args.Add("-d");
            }

            if (options.WriteBitmapIndex)
            {
                args.Add("--write-bitmap-index");
            }

            if (options.Geometric)
            {
                args.Add("--geometric=2");
            }

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="RepackAsync"/>.</summary>
        public void Repack(RepackOptions? options = null) => SyncRunner.Run(() => RepackAsync(options));

        /// <summary>Verifies object database connectivity and integrity (<c>git fsck</c>).</summary>
        public async Task<FsckResult> FsckAsync(FsckOptions? options = null, CancellationToken cancellationToken = default)
        {
            options ??= new FsckOptions();
            var args = new List<string> { "fsck" };

            if (options.Full)
            {
                args.Add("--full");
            }

            if (options.Strict)
            {
                args.Add("--strict");
            }

            if (options.ConnectivityOnly)
            {
                args.Add("--connectivity-only");
            }

            if (options.NoDangling)
            {
                args.Add("--no-dangling");
            }

            var result = await _context.RunAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var combined = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput
                : result.StandardOutput + "\n" + result.StandardError;

            var findings = combined.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            return new FsckResult(result.IsSuccess, findings, combined);
        }

        /// <summary>Synchronous wrapper for <see cref="FsckAsync"/>.</summary>
        public FsckResult Fsck(FsckOptions? options = null) => SyncRunner.Run(() => FsckAsync(options));

        /// <summary>
        /// Writes a commit-graph file with changed-path Bloom filters to accelerate log and path-filtered diff queries.
        /// </summary>
        public Task WriteCommitGraphAsync(CancellationToken cancellationToken = default)
        {
            return _context.RunAsync(CommitGraphWriteArgs, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="WriteCommitGraphAsync"/>.</summary>
        public void WriteCommitGraph() => SyncRunner.Run(() => WriteCommitGraphAsync());

        /// <summary>
        /// Removes untracked (and optionally ignored) files from the working tree (<c>git clean</c>)
        /// and returns the list of removed (or dry-run matched) paths.
        /// </summary>
        public async Task<IReadOnlyList<string>> CleanAsync(
            CleanOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new CleanOptions();
            var args = new List<string> { "clean", options.DryRun ? "-n" : "-f" };

            if (options.IncludeDirectories)
            {
                args.Add("-d");
            }

            if (options.OnlyIgnored)
            {
                args.Add("-X");
            }
            else if (options.IncludeIgnored)
            {
                args.Add("-x");
            }

            if (options.PathSpec != null && options.PathSpec.Count > 0)
            {
                args.Add("--");
                args.AddRange(options.PathSpec);
            }

            var result = await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return ParseCleanOutput(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="CleanAsync"/>.</summary>
        public IReadOnlyList<string> Clean(CleanOptions? options = null) =>
            SyncRunner.Run(() => CleanAsync(options));

        private static IReadOnlyList<string> ParseCleanOutput(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<string>();
            }

            var lines = output.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            var paths = new List<string>(lines.Length);
            foreach (var line in lines)
            {
                if (line.StartsWith("Removing ", StringComparison.Ordinal))
                {
                    paths.Add(line.Substring("Removing ".Length).Trim());
                }
                else if (line.StartsWith("Would remove ", StringComparison.Ordinal))
                {
                    paths.Add(line.Substring("Would remove ".Length).Trim());
                }
            }

            return paths;
        }
    }
}
