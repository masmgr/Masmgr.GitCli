using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    /// <summary>
    /// Operations for inspecting, updating, and synchronizing Git submodules.
    /// </summary>
    public sealed class SubmoduleOperations
    {
        private static readonly string[] SubmoduleStatusArgs = { "submodule", "status" };
        private static readonly string[] SubmoduleStatusRecursiveArgs = { "submodule", "status", "--recursive" };
        private static readonly string[] SubmoduleSyncArgs = { "submodule", "sync" };
        private static readonly string[] SubmoduleSyncRecursiveArgs = { "submodule", "sync", "--recursive" };

        private readonly GitRepositoryContext _context;

        internal SubmoduleOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        /// <summary>Lists submodules and their initialization/checkout status (<c>git submodule status</c>).</summary>
        public async Task<IReadOnlyList<SubmoduleInfo>> ListAsync(
            bool recursive = false,
            CancellationToken cancellationToken = default)
        {
            var args = recursive ? SubmoduleStatusRecursiveArgs : SubmoduleStatusArgs;
            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return SubmoduleParser.Parse(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="ListAsync"/>.</summary>
        public IReadOnlyList<SubmoduleInfo> List(bool recursive = false) =>
            SyncRunner.Run(() => ListAsync(recursive));

        /// <summary>Updates registered submodules (<c>git submodule update</c>).</summary>
        public Task UpdateAsync(
            SubmoduleUpdateOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= new SubmoduleUpdateOptions();
            var args = new List<string> { "submodule", "update" };

            if (options.Init)
            {
                args.Add("--init");
            }

            if (options.Recursive)
            {
                args.Add("--recursive");
            }

            if (options.Remote)
            {
                args.Add("--remote");
            }

            return _context.RunExclusiveAsync(
                args,
                credentials: options.Credentials ?? _context.DefaultCredentials,
                target: new CredentialTarget(null),
                cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="UpdateAsync"/>.</summary>
        public void Update(SubmoduleUpdateOptions? options = null) =>
            SyncRunner.Run(() => UpdateAsync(options));

        /// <summary>Synchronizes submodule remote URL configuration (<c>git submodule sync</c>).</summary>
        public Task SyncAsync(bool recursive = false, CancellationToken cancellationToken = default)
        {
            var args = recursive ? SubmoduleSyncRecursiveArgs : SubmoduleSyncArgs;
            return _context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="SyncAsync"/>.</summary>
        public void Sync(bool recursive = false) => SyncRunner.Run(() => SyncAsync(recursive));
    }
}
