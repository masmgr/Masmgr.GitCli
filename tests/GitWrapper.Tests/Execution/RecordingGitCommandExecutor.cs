using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Credentials;
using GitWrapper.Execution;
using GitWrapper.Operations;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    internal sealed class RecordingGitCommandExecutor : IGitCommandExecutor
    {
        private readonly GitCommandResult _defaultResult;
        private List<GitCommandRequest> _requests = new();

        public IReadOnlyList<GitCommandRequest> Requests => _requests;

        // Start a fresh recording and leave the previous group available for assertions.
        public IReadOnlyList<GitCommandRequest> TakeRequests()
        {
            var completed = _requests;
            _requests = new List<GitCommandRequest>();
            return completed;
        }

        public Func<GitCommandRequest, GitCommandResult?>? Respond { get; set; }

        public Dictionary<string, GitCommandResult> CommandResults { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, byte[]> BinaryOutputs { get; } = new(StringComparer.Ordinal);

        public GitCommandRequest SingleRequest(string command) =>
            Assert.Single(Requests, request => CommandName(request) == command);

        private static string CommandName(GitCommandRequest request)
        {
            var args = request.Arguments;
            if (args.Count == 0)
            {
                return string.Empty;
            }

            return args.Count > 1 && args[0] == "--literal-pathspecs" ? args[1] : args[0];
        }

        // Argument tests start with an open context so discovery does not consume a recorded response.
        public GitRepository CreateRepository(string path, GitCredentials? credentials = null) =>
            new GitRepository(new GitRepositoryContext(path, this, credentials));

        public RecordingGitCommandExecutor(int exitCode = 0, string stdout = "", string stderr = "")
        {
            _defaultResult = new GitCommandResult(exitCode, stdout, stderr, TimeSpan.Zero);
        }

        private (GitCommandResult Result, byte[]? Bytes) RecordAndResolve(GitCommandRequest request, CancellationToken token)
        {
            _requests.Add(request);
            token.ThrowIfCancellationRequested();
            var response = Respond?.Invoke(request);
            if (response != null)
            {
                return (response, null);
            }

            var command = CommandName(request);
            CommandResults.TryGetValue(command, out var result);
            BinaryOutputs.TryGetValue(command, out var bytes);
            return (result ?? _defaultResult, bytes);
        }

        private GitBinaryCommandResult ResolveBinary(GitCommandRequest request, CancellationToken token)
        {
            var (result, bytes) = RecordAndResolve(request, token);
            return new GitBinaryCommandResult(result.ExitCode, bytes ?? Encoding.UTF8.GetBytes(result.StandardOutput),
                result.StandardError, result.Duration);
        }

        public Task<GitCommandResult> ExecuteAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(RecordAndResolve(request, cancellationToken).Result);

        public Task<GitBinaryCommandResult> ExecuteBinaryAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ResolveBinary(request, cancellationToken));

        public Task<GitCommandResult> ExecuteToStreamAsync(
            GitCommandRequest request,
            Stream standardOutputDestination,
            CancellationToken cancellationToken = default)
        {
            var result = ResolveBinary(request, cancellationToken);
            var bytes = result.StandardOutput;
            // Exercise consumers that must accept a write before the first task is returned.
            standardOutputDestination.Write(bytes, 0, bytes.Length);
            return Task.FromResult(new GitCommandResult(result.ExitCode, string.Empty, result.StandardError, result.Duration));
        }

        public async IAsyncEnumerable<string> StreamLinesAsync(
            GitCommandRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var result = await ExecuteAsync(request, cancellationToken);
            using var reader = new StringReader(result.StandardOutput);
            while (reader.ReadLine() is string line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return line;
            }

            if (!result.IsSuccess && request.ThrowOnNonZeroExitCode)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, request.Arguments);
            }
        }
    }
}
