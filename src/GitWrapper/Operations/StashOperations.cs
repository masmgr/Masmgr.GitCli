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
    /// Operations for managing Git stashes.
    /// </summary>
    public sealed class StashOperations
    {
        private static readonly string[] StashClearArgs = { "stash", "clear" };

        private readonly GitRepositoryContext _context;

        internal StashOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        public async Task<IReadOnlyList<Stash>> ListAsync(CancellationToken cancellationToken = default)
        {
            var result = await _context.RunAsync(
                new[] { "stash", "list", "--format=" + StashParser.FormatString, "-z" },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return StashParser.Parse(result.StandardOutput);
        }

        public IReadOnlyList<Stash> List() => SyncRunner.Run(() => ListAsync());

        public async Task<Stash?> AddAsync(
            string? message = null,
            StashOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new StashOptions();
            var args = new List<string> { "stash", "push" };

            if (options.IncludeUntracked)
            {
                args.Add("--include-untracked");
            }

            if (options.IncludeIgnored)
            {
                args.Add("--all");
            }

            if (options.KeepIndex)
            {
                args.Add("--keep-index");
            }

            if (!string.IsNullOrWhiteSpace(message))
            {
                args.Add("-m");
                args.Add(message!);
            }

            var result = await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.StandardOutput.IndexOf("No local changes to save", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return null;
            }

            var list = await ListAsync(cancellationToken).ConfigureAwait(false);
            return list.Count > 0 ? list[0] : null;
        }

        public Stash? Add(string? message = null, StashOptions? options = null) =>
            SyncRunner.Run(() => AddAsync(message, options));

        public Task ApplyAsync(int index = 0, bool restoreIndex = false, CancellationToken cancellationToken = default)
        {
            var args = new List<string> { "stash", "apply" };
            if (restoreIndex)
            {
                args.Add("--index");
            }

            args.Add($"stash@{{{index}}}");
            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        public void Apply(int index = 0, bool restoreIndex = false) =>
            SyncRunner.Run(() => ApplyAsync(index, restoreIndex));

        public Task PopAsync(int index = 0, bool restoreIndex = false, CancellationToken cancellationToken = default)
        {
            var args = new List<string> { "stash", "pop" };
            if (restoreIndex)
            {
                args.Add("--index");
            }

            args.Add($"stash@{{{index}}}");
            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        public void Pop(int index = 0, bool restoreIndex = false) =>
            SyncRunner.Run(() => PopAsync(index, restoreIndex));

        public Task RemoveAsync(int index = 0, CancellationToken cancellationToken = default)
        {
            return _context.RunAsync(
                new[] { "stash", "drop", $"stash@{{{index}}}" },
                cancellationToken: cancellationToken);
        }

        public void Remove(int index = 0) => SyncRunner.Run(() => RemoveAsync(index));

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            return _context.RunAsync(StashClearArgs, cancellationToken: cancellationToken);
        }

        public void Clear() => SyncRunner.Run(() => ClearAsync());
    }
}
