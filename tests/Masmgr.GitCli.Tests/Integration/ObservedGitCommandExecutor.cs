using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Tests.Integration
{
    // Observe real commands within the repository lease, before control returns to the caller.
    internal sealed class ObservedGitCommandExecutor(ConcurrencyTestTrace trace, string role) : IGitCommandExecutor, IGitOutputReader
    {
        private readonly CliWrapGitCommandExecutor _git = new(defaultTimeout: TimeSpan.FromSeconds(30));

        internal Action<GitCommandRequest>? Starting { get; set; }
        internal Action<GitCommandRequest>? Completed { get; set; }

        private void OnStarting(GitCommandRequest request)
        {
            trace.Record($"Starting {role} {request.CommandName()}");
            Starting?.Invoke(request);
        }

        private void OnCompleted(GitCommandRequest request)
        {
            trace.Completed($"{role} {request.CommandName()}");
            Completed?.Invoke(request);
        }

        public Task<GitCommandResult> ExecuteAsync(GitCommandRequest request, CancellationToken cancellationToken = default) =>
            ObserveAsync(request, () => _git.ExecuteAsync(request, cancellationToken));

        public Task<GitBinaryCommandResult> ExecuteBinaryAsync(GitCommandRequest request, CancellationToken cancellationToken = default) =>
            ObserveAsync(request, () => _git.ExecuteBinaryAsync(request, cancellationToken));

        public Task<GitCommandResult> ExecuteToStreamAsync(GitCommandRequest request, Stream standardOutputDestination,
            CancellationToken cancellationToken = default) =>
            ObserveAsync(request, () => _git.ExecuteToStreamAsync(request, standardOutputDestination, cancellationToken));

        private async Task<T> ObserveAsync<T>(GitCommandRequest request, Func<Task<T>> execute)
        {
            OnStarting(request);
            var result = await execute();
            OnCompleted(request);
            return result;
        }

        public async Task ReadOutputAsync(GitCommandRequest request, Func<Stream, CancellationToken, Task> read,
            CancellationToken cancellationToken)
        {
            OnStarting(request);
            await ((IGitOutputReader)_git).ReadOutputAsync(request, read, cancellationToken);
            OnCompleted(request);
        }

        public async IAsyncEnumerable<string> StreamLinesAsync(GitCommandRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            OnStarting(request);
            await foreach (var line in _git.StreamLinesAsync(request, cancellationToken))
            {
                yield return line;
            }
            OnCompleted(request);
        }
    }
}
