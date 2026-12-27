using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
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

        /// <summary>Lists all configured remotes and their fetch/push URLs.</summary>
        public async Task<IReadOnlyList<Remote>> ListAsync(CancellationToken cancellationToken = default)
        {
            var result = await _context.QueryAsync(RemoteVerboseArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
            return RemoteParser.Parse(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="ListAsync"/>.</summary>
        public IReadOnlyList<Remote> List() => SyncRunner.Run(() => ListAsync());

        /// <summary>Gets a configured remote by name, or <see langword="null"/> if not found.</summary>
        public async Task<Remote?> GetAsync(string name, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(name, nameof(name), "Remote name cannot be empty.");

            var remotes = await ListAsync(cancellationToken).ConfigureAwait(false);
            return remotes.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
        }

        /// <summary>Synchronous wrapper for <see cref="GetAsync"/>.</summary>
        public Remote? Get(string name) => SyncRunner.Run(() => GetAsync(name));

        /// <summary>Adds a new remote (<c>git remote add</c>).</summary>
        public async Task<Remote> AddAsync(string name, string url, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(name, nameof(name), "Remote name cannot be empty.");
            Guard.NotNullOrWhiteSpace(url, nameof(url), "Remote URL cannot be empty.");

            await _context.RunExclusiveAsync(new[] { "remote", "add", "--", name, url }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new Remote(name, url, url);
        }

        /// <summary>Synchronous wrapper for <see cref="AddAsync"/>.</summary>
        public Remote Add(string name, string url) => SyncRunner.Run(() => AddAsync(name, url));

        /// <summary>Removes an existing remote (<c>git remote remove</c>).</summary>
        public Task RemoveAsync(string name, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(name, nameof(name), "Remote name cannot be empty.");
            return _context.RunExclusiveAsync(new[] { "remote", "remove", "--", name }, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="RemoveAsync"/>.</summary>
        public void Remove(string name) => SyncRunner.Run(() => RemoveAsync(name));

        /// <summary>Updates the fetch or push URL of an existing remote (<c>git remote set-url</c>).</summary>
        public Task UpdateUrlAsync(
            string name,
            string newUrl,
            bool pushUrlOnly = false,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(name, nameof(name), "Remote name cannot be empty.");
            Guard.NotNullOrWhiteSpace(newUrl, nameof(newUrl), "New URL cannot be empty.");

            var args = new List<string> { "remote", "set-url" };
            if (pushUrlOnly)
            {
                args.Add("--push");
            }

            args.Add("--");
            args.Add(name);
            args.Add(newUrl);

            return _context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="UpdateUrlAsync"/>.</summary>
        public void UpdateUrl(string name, string newUrl, bool pushUrlOnly = false) =>
            SyncRunner.Run(() => UpdateUrlAsync(name, newUrl, pushUrlOnly));
    }
}
