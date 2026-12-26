using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations for managing Git remotes.
    /// </summary>
    public sealed class RemoteOperations
    {
        private static readonly string[] RemoteVerboseArgs = { "remote", "-v" };

        private readonly GitRepositoryContext _context;

        internal RemoteOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        public async Task<IReadOnlyList<Remote>> ListAsync(CancellationToken cancellationToken = default)
        {
            var result = await _context.RunAsync(RemoteVerboseArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
            return RemoteParser.Parse(result.StandardOutput);
        }

        public IReadOnlyList<Remote> List() => SyncRunner.Run(() => ListAsync());

        public async Task<Remote?> GetAsync(string name, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Remote name cannot be empty.", nameof(name));
            }

            var remotes = await ListAsync(cancellationToken).ConfigureAwait(false);
            return remotes.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
        }

        public Remote? Get(string name) => SyncRunner.Run(() => GetAsync(name));

        public async Task<Remote> AddAsync(string name, string url, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Remote name cannot be empty.", nameof(name));
            }

            if (string.IsNullOrWhiteSpace(url))
            {
                throw new ArgumentException("Remote URL cannot be empty.", nameof(url));
            }

            await _context.RunAsync(new[] { "remote", "add", name, url }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new Remote(name, url, url);
        }

        public Remote Add(string name, string url) => SyncRunner.Run(() => AddAsync(name, url));

        public Task RemoveAsync(string name, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Remote name cannot be empty.", nameof(name));
            }

            return _context.RunAsync(new[] { "remote", "remove", name }, cancellationToken: cancellationToken);
        }

        public void Remove(string name) => SyncRunner.Run(() => RemoveAsync(name));

        public Task UpdateUrlAsync(
            string name,
            string newUrl,
            bool pushUrlOnly = false,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Remote name cannot be empty.", nameof(name));
            }

            if (string.IsNullOrWhiteSpace(newUrl))
            {
                throw new ArgumentException("New URL cannot be empty.", nameof(newUrl));
            }

            var args = new List<string> { "remote", "set-url" };
            if (pushUrlOnly)
            {
                args.Add("--push");
            }

            args.Add(name);
            args.Add(newUrl);

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        public void UpdateUrl(string name, string newUrl, bool pushUrlOnly = false) =>
            SyncRunner.Run(() => UpdateUrlAsync(name, newUrl, pushUrlOnly));
    }
}
