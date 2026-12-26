using System;
using System.Collections.Generic;
using System.Linq;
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
    /// Operations on the Git index and working tree (status, stage, unstage, remove, move).
    /// </summary>
    public sealed class IndexOperations
    {
        private static readonly string[] AddAllArgs = { "add", "--all" };
        private static readonly string[] VerifyHeadArgs = { "rev-parse", "--verify", "HEAD" };

        private readonly GitRepositoryContext _context;

        internal IndexOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        /// <summary>Retrieves the working tree and index status (<c>git status --porcelain=v2 --branch -z</c>).</summary>
        public async Task<RepositoryStatus> RetrieveStatusAsync(
            StatusOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new StatusOptions();
            var args = new List<string> { "status", "--porcelain=v2", "--branch", "-z" };

            if (options.IncludeUntracked || options.IncludeIgnored)
            {
                args.Add("--untracked-files=all");
            }
            else
            {
                args.Add("--untracked-files=no");
            }

            if (options.IncludeIgnored)
            {
                args.Add("--ignored=matching");
            }

            if (options.PathSpec != null && options.PathSpec.Count > 0)
            {
                args.Add("--");
                args.AddRange(options.PathSpec);
            }

            var result = await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return StatusPorcelainV2Parser.Parse(result.StandardOutput, options.IncludeUntracked);
        }

        /// <summary>Synchronous wrapper for <see cref="RetrieveStatusAsync"/>.</summary>
        public RepositoryStatus RetrieveStatus(StatusOptions? options = null) =>
            SyncRunner.Run(() => RetrieveStatusAsync(options));

        /// <summary>Stages a single file path (<c>git add</c>).</summary>
        public Task StageAsync(string path, StageOptions? options = null, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(path, nameof(path), "Path cannot be empty.");
            return StageAsync(new[] { path }, options, cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="StageAsync(string, StageOptions?, CancellationToken)"/>.</summary>
        public void Stage(string path, StageOptions? options = null) =>
            SyncRunner.Run(() => StageAsync(path, options));

        /// <summary>Stages multiple file paths (<c>git add</c>).</summary>
        public async Task StageAsync(
            IEnumerable<string> paths,
            StageOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNull(paths, nameof(paths));

            var pathList = paths.ToList();
            if (pathList.Count == 0)
            {
                return;
            }

            options ??= new StageOptions();
            var args = new List<string> { "--literal-pathspecs", "add" };

            if (options.IncludeIgnored)
            {
                args.Add("--force");
            }

            if (options.UpdateOnly)
            {
                args.Add("--update");
            }

            args.Add("--");
            args.AddRange(pathList);

            await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Synchronous wrapper for <see cref="StageAsync(IEnumerable{string}, StageOptions?, CancellationToken)"/>.</summary>
        public void Stage(IEnumerable<string> paths, StageOptions? options = null) =>
            SyncRunner.Run(() => StageAsync(paths, options));

        /// <summary>Stages all new, modified, and deleted files (<c>git add --all</c>).</summary>
        public Task StageAllAsync(CancellationToken cancellationToken = default)
        {
            return _context.RunAsync(AddAllArgs, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="StageAllAsync"/>.</summary>
        public void StageAll() => SyncRunner.Run(() => StageAllAsync());

        /// <summary>Unstages a single file path from the index.</summary>
        public Task UnstageAsync(string path, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(path, nameof(path), "Path cannot be empty.");
            return UnstageAsync(new[] { path }, cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="UnstageAsync(string, CancellationToken)"/>.</summary>
        public void Unstage(string path) => SyncRunner.Run(() => UnstageAsync(path));

        /// <summary>Unstages multiple file paths from the index (uses <c>git rm --cached</c> on unborn branches).</summary>
        public async Task UnstageAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
        {
            Guard.NotNull(paths, nameof(paths));

            var pathList = paths.ToList();
            if (pathList.Count == 0)
            {
                return;
            }

            // Check if HEAD exists; on an unborn branch, use `git rm --cached`.
            var headCheck = await _context.RunAsync(
                VerifyHeadArgs,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var args = new List<string> { "--literal-pathspecs" };
            if (headCheck.IsSuccess)
            {
                args.Add("restore");
                args.Add("--staged");
                args.Add("--");
                args.AddRange(pathList);
            }
            else
            {
                args.Add("rm");
                args.Add("--cached");
                args.Add("-r");
                args.Add("--");
                args.AddRange(pathList);
            }

            await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Synchronous wrapper for <see cref="UnstageAsync(IEnumerable{string}, CancellationToken)"/>.</summary>
        public void Unstage(IEnumerable<string> paths) => SyncRunner.Run(() => UnstageAsync(paths));

        /// <summary>Removes files from the index and optionally from the working directory (<c>git rm</c>).</summary>
        public async Task RemoveAsync(
            IEnumerable<string> paths,
            bool removeFromWorkingDirectory = true,
            bool force = false,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNull(paths, nameof(paths));

            var pathList = paths.ToList();
            if (pathList.Count == 0)
            {
                return;
            }

            var args = new List<string> { "--literal-pathspecs", "rm" };
            if (!removeFromWorkingDirectory)
            {
                args.Add("--cached");
            }

            if (force)
            {
                args.Add("-f");
            }

            args.Add("--");
            args.AddRange(pathList);

            await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Synchronous wrapper for <see cref="RemoveAsync"/>.</summary>
        public void Remove(IEnumerable<string> paths, bool removeFromWorkingDirectory = true, bool force = false) =>
            SyncRunner.Run(() => RemoveAsync(paths, removeFromWorkingDirectory, force));

        /// <summary>Moves or renames a tracked file (<c>git mv</c>).</summary>
        public async Task MoveAsync(
            string sourcePath,
            string destinationPath,
            bool force = false,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(sourcePath, nameof(sourcePath), "Source path cannot be empty.");
            Guard.NotNullOrWhiteSpace(destinationPath, nameof(destinationPath), "Destination path cannot be empty.");

            var args = new List<string> { "mv" };
            if (force)
            {
                args.Add("-f");
            }

            args.Add("--");
            args.Add(sourcePath);
            args.Add(destinationPath);

            await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Synchronous wrapper for <see cref="MoveAsync"/>.</summary>
        public void Move(string sourcePath, string destinationPath, bool force = false) =>
            SyncRunner.Run(() => MoveAsync(sourcePath, destinationPath, force));
    }
}
