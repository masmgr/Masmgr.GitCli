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
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    internal class RecordingGitCommandExecutor : IGitCommandExecutor
    {
        // Opt in explicitly so tests of the public executor contract still use buffered reads.
        internal sealed class Streaming : RecordingGitCommandExecutor, IGitOutputReader
        {
            internal GitCommandRequest? LastOutputRead { get; private set; }

            public async Task ReadOutputAsync(GitCommandRequest request, Func<Stream, CancellationToken, Task> read,
                CancellationToken cancellationToken)
            {
                LastOutputRead = request;
                var (result, bytes) = ResolveBinary(request, cancellationToken);
                using var output = new MemoryStream(bytes, writable: false);
                await read(output, cancellationToken);
                await CompleteAsync(request, result);
            }
        }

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
        public GitRepository CreateRepository(string path, GitCredentials? credentials = null)
        {
            var location = RepositoryLocation.ForDestination(path, bare: false);
            var options = new GitRepositoryOptions { CommandExecutor = this, DefaultCredentials = credentials };
            return new GitRepository(GitRepositoryContext.ForRepository(location, new RepositorySettings(options)));
        }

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

        private static Task<GitCommandResult> CompleteAsync(GitCommandRequest request, GitCommandResult result)
        {
            if (!result.IsSuccess && request.ThrowOnNonZeroExitCode)
            {
                var error = GitRepositoryContext.CreateClassifiedException(result, request.Arguments);
                return Task.FromException<GitCommandResult>(error);
            }

            return Task.FromResult(result);
        }

        private static GitCommandResult WithoutOutput(GitCommandResult result) =>
            new GitCommandResult(result.ExitCode, string.Empty, result.StandardError, result.Duration);

        private (GitCommandResult Result, byte[] Bytes) ResolveBinary(GitCommandRequest request, CancellationToken token)
        {
            var (result, bytes) = RecordAndResolve(request, token);
            return (WithoutOutput(result), bytes ?? Encoding.UTF8.GetBytes(result.StandardOutput));
        }

        public Task<GitCommandResult> ExecuteAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            var result = RecordAndResolve(request, cancellationToken).Result;
            return CompleteAsync(request, result);
        }

        public async Task<GitBinaryCommandResult> ExecuteBinaryAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            var (result, bytes) = ResolveBinary(request, cancellationToken);
            await CompleteAsync(request, result);
            return new GitBinaryCommandResult(result.ExitCode, bytes, result.StandardError, result.Duration);
        }

        public Task<GitCommandResult> ExecuteToStreamAsync(
            GitCommandRequest request,
            Stream standardOutputDestination,
            CancellationToken cancellationToken = default)
        {
            var (result, bytes) = ResolveBinary(request, cancellationToken);
            // Exercise consumers that must accept a write before the first task is returned.
            standardOutputDestination.Write(bytes, 0, bytes.Length);
            return CompleteAsync(request, result);
        }

        public async IAsyncEnumerable<string> StreamLinesAsync(
            GitCommandRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var result = RecordAndResolve(request, cancellationToken).Result;
            using var reader = new StringReader(result.StandardOutput);
            while (reader.ReadLine() is string line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return line;
            }

            await CompleteAsync(request, WithoutOutput(result));
        }
    }
}
