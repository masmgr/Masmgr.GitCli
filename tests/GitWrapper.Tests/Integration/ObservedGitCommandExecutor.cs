using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;

namespace GitWrapper.Tests.Integration
{
    // Observe real commands within the repository lease, before control returns to the caller.
    internal sealed class ObservedGitCommandExecutor : IGitCommandExecutor, IGitOutputReader
    {
        private readonly CliWrapGitCommandExecutor _git = new();

        internal Action<string>? Starting { get; set; }
        internal Action<string>? Completed { get; set; }

        public Task<GitCommandResult> ExecuteAsync(GitCommandRequest request, CancellationToken cancellationToken = default) =>
            ObserveAsync(request, () => _git.ExecuteAsync(request, cancellationToken));

        public Task<GitBinaryCommandResult> ExecuteBinaryAsync(GitCommandRequest request, CancellationToken cancellationToken = default) =>
            ObserveAsync(request, () => _git.ExecuteBinaryAsync(request, cancellationToken));

        public Task<GitCommandResult> ExecuteToStreamAsync(GitCommandRequest request, Stream standardOutputDestination,
            CancellationToken cancellationToken = default) =>
            ObserveAsync(request, () => _git.ExecuteToStreamAsync(request, standardOutputDestination, cancellationToken));

        private async Task<T> ObserveAsync<T>(GitCommandRequest request, Func<Task<T>> execute)
        {
            Starting?.Invoke(request.CommandName());
            var result = await execute();
            Completed?.Invoke(request.CommandName());
            return result;
        }

        public async Task ReadOutputAsync(GitCommandRequest request, Func<Stream, CancellationToken, Task> read,
            CancellationToken cancellationToken)
        {
            Starting?.Invoke(request.CommandName());
            await ((IGitOutputReader)_git).ReadOutputAsync(request, read, cancellationToken);
            Completed?.Invoke(request.CommandName());
        }

        public async IAsyncEnumerable<string> StreamLinesAsync(GitCommandRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Starting?.Invoke(request.CommandName());
            await foreach (var line in _git.StreamLinesAsync(request, cancellationToken))
            {
                yield return line;
            }
            Completed?.Invoke(request.CommandName());
        }
    }
}
