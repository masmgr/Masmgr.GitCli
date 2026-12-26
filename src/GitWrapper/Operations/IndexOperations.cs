using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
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

        public async Task<RepositoryStatus> RetrieveStatusAsync(
            StatusOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new StatusOptions();
            var args = new List<string> { "status", "--porcelain=v2", "--branch", "-z" };

            if (options.IncludeUntracked)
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
            return StatusPorcelainV2Parser.Parse(result.StandardOutput);
        }

        public RepositoryStatus RetrieveStatus(StatusOptions? options = null) =>
            SyncRunner.Run(() => RetrieveStatusAsync(options));

        public Task StageAsync(string path, StageOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Path cannot be empty.", nameof(path));
            }

            return StageAsync(new[] { path }, options, cancellationToken);
        }

        public void Stage(string path, StageOptions? options = null) =>
            SyncRunner.Run(() => StageAsync(path, options));

        public async Task StageAsync(
            IEnumerable<string> paths,
            StageOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (paths == null)
            {
                throw new ArgumentNullException(nameof(paths));
            }

            var pathList = paths.ToList();
            if (pathList.Count == 0)
            {
                return;
            }

            options ??= new StageOptions();
            var args = new List<string> { "add" };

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

        public void Stage(IEnumerable<string> paths, StageOptions? options = null) =>
            SyncRunner.Run(() => StageAsync(paths, options));

        public Task StageAllAsync(CancellationToken cancellationToken = default)
        {
            return _context.RunAsync(AddAllArgs, cancellationToken: cancellationToken);
        }

        public void StageAll() => SyncRunner.Run(() => StageAllAsync());

        public Task UnstageAsync(string path, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Path cannot be empty.", nameof(path));
            }

            return UnstageAsync(new[] { path }, cancellationToken);
        }

        public void Unstage(string path) => SyncRunner.Run(() => UnstageAsync(path));

        public async Task UnstageAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
        {
            if (paths == null)
            {
                throw new ArgumentNullException(nameof(paths));
            }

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

            var args = new List<string>();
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

        public void Unstage(IEnumerable<string> paths) => SyncRunner.Run(() => UnstageAsync(paths));

        public async Task RemoveAsync(
            IEnumerable<string> paths,
            bool removeFromWorkingDirectory = true,
            bool force = false,
            CancellationToken cancellationToken = default)
        {
            if (paths == null)
            {
                throw new ArgumentNullException(nameof(paths));
            }

            var pathList = paths.ToList();
            if (pathList.Count == 0)
            {
                return;
            }

            var args = new List<string> { "rm" };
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

        public void Remove(IEnumerable<string> paths, bool removeFromWorkingDirectory = true, bool force = false) =>
            SyncRunner.Run(() => RemoveAsync(paths, removeFromWorkingDirectory, force));

        public async Task MoveAsync(
            string sourcePath,
            string destinationPath,
            bool force = false,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));
            }

            if (string.IsNullOrWhiteSpace(destinationPath))
            {
                throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));
            }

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

        public void Move(string sourcePath, string destinationPath, bool force = false) =>
            SyncRunner.Run(() => MoveAsync(sourcePath, destinationPath, force));
    }
}
