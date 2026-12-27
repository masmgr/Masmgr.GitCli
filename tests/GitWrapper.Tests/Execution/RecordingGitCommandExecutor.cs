using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Credentials;
using GitWrapper.Execution;

namespace GitWrapper.Tests.Execution
{
    internal sealed class RecordingGitCommandExecutor : IGitCommandExecutor
    {
        private readonly int _exitCode;
        private readonly string _stdout;
        private readonly string _stderr;

        public List<GitCommandRequest> Requests { get; } = new();

        public Queue<GitCommandResult> Responses { get; } = new();

        public Dictionary<string, GitCommandResult> CommandResults { get; } = new(StringComparer.Ordinal);

        public byte[] BinaryOutput { get; set; } = Array.Empty<byte>();

        // Argument tests start with an open context so discovery does not consume a recorded response.
        public GitRepository CreateRepository(string path, GitCredentials? credentials = null) =>
            new GitRepository(new Operations.GitRepositoryContext(path, this, credentials));

        public RecordingGitCommandExecutor(int exitCode = 0, string stdout = "", string stderr = "")
        {
            _exitCode = exitCode;
            _stdout = stdout;
            _stderr = stderr;
        }

        public Task<GitCommandResult> ExecuteAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (Responses.Count > 0)
            {
                return Task.FromResult(Responses.Dequeue());
            }

            return Task.FromResult(CommandResults.TryGetValue(request.Arguments[0], out var result)
                ? result
                : new GitCommandResult(_exitCode, _stdout, _stderr, TimeSpan.Zero));
        }

        public Task<GitBinaryCommandResult> ExecuteBinaryAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new GitBinaryCommandResult(_exitCode, BinaryOutput, _stderr, TimeSpan.Zero));
        }

        public Task<GitCommandResult> ExecuteToStreamAsync(
            GitCommandRequest request,
            Stream standardOutputDestination,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            standardOutputDestination.Write(BinaryOutput, 0, BinaryOutput.Length);
            return Task.FromResult(new GitCommandResult(_exitCode, string.Empty, _stderr, TimeSpan.Zero));
        }

        public async IAsyncEnumerable<string> StreamLinesAsync(
            GitCommandRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            await Task.CompletedTask;
            yield break;
        }
    }
}
