using System;
using System.Collections.Generic;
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

        /// <summary>Lists all stash entries (<c>git stash list</c>).</summary>
        public async Task<IReadOnlyList<Stash>> ListAsync(CancellationToken cancellationToken = default)
        {
            var result = await _context.QueryAsync(
                new[] { "stash", "list", "--format=" + StashParser.FormatString, "-z" },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return StashParser.Parse(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="ListAsync"/>.</summary>
        public IReadOnlyList<Stash> List() => SyncRunner.Run(() => ListAsync());

        /// <summary>Saves local modifications to a new stash entry, or returns <see langword="null"/> if there are no changes to save.</summary>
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

            if (message != null)
            {
                args.Add("-m");
                args.Add(Guard.NotNullOrWhiteSpace(message, nameof(message)));
            }

            using var lease = await _context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            var result = await lease.Context.RunExclusiveAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.StandardOutput.TrimEnd(ParserPrimitives.LineSeparators) == "No local changes to save")
            {
                return null;
            }

            var list = await new StashOperations(lease.Context).ListAsync(cancellationToken).ConfigureAwait(false);
            return list.Count > 0 ? list[0] : null;
        }

        /// <summary>Synchronous wrapper for <see cref="AddAsync"/>.</summary>
        public Stash? Add(string? message = null, StashOptions? options = null) =>
            SyncRunner.Run(() => AddAsync(message, options));

        private static string Selector(int index)
        {
            Guard.NonNegative(index, nameof(index));
            return $"stash@{{{index}}}";
        }

        /// <summary>Applies a stash entry to the working tree without removing it from the stash list.</summary>
        public Task ApplyAsync(int index = 0, bool restoreIndex = false, CancellationToken cancellationToken = default)
        {
            var args = new List<string> { "stash", "apply" };
            if (restoreIndex)
            {
                args.Add("--index");
            }

            args.Add(Selector(index));
            return _context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="ApplyAsync"/>.</summary>
        public void Apply(int index = 0, bool restoreIndex = false) =>
            SyncRunner.Run(() => ApplyAsync(index, restoreIndex));

        /// <summary>Applies a stash entry and removes it from the stash list (<c>git stash pop</c>).</summary>
        public Task PopAsync(int index = 0, bool restoreIndex = false, CancellationToken cancellationToken = default)
        {
            var args = new List<string> { "stash", "pop" };
            if (restoreIndex)
            {
                args.Add("--index");
            }

            args.Add(Selector(index));
            return _context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="PopAsync"/>.</summary>
        public void Pop(int index = 0, bool restoreIndex = false) =>
            SyncRunner.Run(() => PopAsync(index, restoreIndex));

        /// <summary>Drops a single stash entry (<c>git stash drop</c>).</summary>
        public Task RemoveAsync(int index = 0, CancellationToken cancellationToken = default)
        {
            return _context.RunExclusiveAsync(
                new[] { "stash", "drop", Selector(index) },
                cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="RemoveAsync"/>.</summary>
        public void Remove(int index = 0) => SyncRunner.Run(() => RemoveAsync(index));

        /// <summary>Removes all stash entries (<c>git stash clear</c>).</summary>
        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            return _context.RunExclusiveAsync(StashClearArgs, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="ClearAsync"/>.</summary>
        public void Clear() => SyncRunner.Run(() => ClearAsync());
    }
}
