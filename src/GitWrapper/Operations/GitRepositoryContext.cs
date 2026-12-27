using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Credentials;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    internal sealed class GitRepositoryContext
    {
        private readonly RepositoryGate? _gate;
        private readonly long? _maxBlobSizeBytes;
        private readonly long? _maxBatchSizeBytes;

        internal BlobReadBudget CreateReadBudget(bool batch) =>
            new BlobReadBudget(_maxBlobSizeBytes, batch ? _maxBatchSizeBytes : null);

        public string WorkingDirectory { get; }

        private IGitCommandExecutor Executor { get; }

        internal bool SupportsStreamingReads => Executor is IGitOutputReader;

        public GitCredentials? DefaultCredentials { get; }

        public GitRepositoryContext(
            string workingDirectory,
            IGitCommandExecutor executor,
            GitCredentials? defaultCredentials,
            int maxConcurrentReads = GitRepositoryOptions.DefaultMaxConcurrentReads,
            long? maxBlobSizeBytes = null,
            long? maxBatchSizeBytes = null)
        {
            WorkingDirectory = Guard.NotNull(workingDirectory, nameof(workingDirectory));
            Executor = Guard.NotNull(executor, nameof(executor));
            DefaultCredentials = defaultCredentials;
            _maxBlobSizeBytes = maxBlobSizeBytes < 0 ? throw new ArgumentOutOfRangeException(nameof(maxBlobSizeBytes)) : maxBlobSizeBytes;
            _maxBatchSizeBytes = maxBatchSizeBytes < 0 ? throw new ArgumentOutOfRangeException(nameof(maxBatchSizeBytes)) : maxBatchSizeBytes;
            _gate = new RepositoryGate(workingDirectory, maxConcurrentReads);
        }

        // Only used inside a lease for a compound operation. Do not flow lock ownership
        // through AsyncLocal: callbacks and unrelated child tasks must still coordinate.
        private GitRepositoryContext(GitRepositoryContext parent)
        {
            WorkingDirectory = parent.WorkingDirectory;
            Executor = parent.Executor;
            DefaultCredentials = parent.DefaultCredentials;
            _maxBlobSizeBytes = parent._maxBlobSizeBytes;
            _maxBatchSizeBytes = parent._maxBatchSizeBytes;
        }

        internal sealed class Lease : IDisposable
        {
            private readonly FileStream? _handle;
            internal GitRepositoryContext Context { get; }

            internal Lease(FileStream? handle, GitRepositoryContext parent)
            {
                _handle = handle;
                Context = new GitRepositoryContext(parent);
            }

            public void Dispose() => _handle?.Dispose();
        }

        internal async Task<Lease> LockAsync(bool exclusive, CancellationToken token)
        {
            var handle = _gate == null ? null : await _gate.EnterAsync(exclusive, token).ConfigureAwait(false);
            return new Lease(handle, this);
        }

        private async Task<FileStream?> EnterAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            if (_gate == null)
            {
                return null;
            }
            return await _gate.EnterAsync(!RepositoryGate.IsRead(arguments), token).ConfigureAwait(false);
        }

        public Task<GitCommandResult> RunAsync(
            IReadOnlyList<string> arguments,
            string? standardInput = null,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            IProgress<GitProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var request = new GitCommandRequest(
                arguments,
                WorkingDirectory,
                standardInput,
                environmentVariables,
                credentials,
                throwOnNonZeroExitCode,
                progress: progress);

            return ExecuteAsync(request, cancellationToken);
        }

        // Discovery runs in the starting directory. Init and clone run outside the new repository.
        internal async Task<GitCommandResult> ExecuteAsync(GitCommandRequest request, CancellationToken cancellationToken)
        {
            using var handle = await EnterAsync(request.Arguments, cancellationToken).ConfigureAwait(false);
            return await Executor.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        }

        internal async Task ReadOutputAsync(IReadOnlyList<string> arguments, string standardInput,
            Func<Stream, CancellationToken, Task> read, CancellationToken cancellationToken)
        {
            if (Executor is IGitOutputReader reader)
            {
                var request = new GitCommandRequest(arguments, WorkingDirectory, standardInput);
                using var handle = await EnterAsync(arguments, cancellationToken).ConfigureAwait(false);
                await reader.ReadOutputAsync(request, read, cancellationToken).ConfigureAwait(false);
                return;
            }

            // Custom executors complete the command before their buffered output is consumed.
            var result = await RunBinaryAsync(arguments, standardInput, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                throw CreateClassifiedException(result, arguments);
            }
            using var buffer = new MemoryStream(result.StandardOutput, writable: false);
            await read(buffer, cancellationToken).ConfigureAwait(false);
        }

        public async Task<GitBinaryCommandResult> RunBinaryAsync(
            IReadOnlyList<string> arguments,
            string? standardInput = null,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            CancellationToken cancellationToken = default)
        {
            var request = new GitCommandRequest(
                arguments,
                WorkingDirectory,
                standardInput,
                environmentVariables,
                credentials,
                throwOnNonZeroExitCode);

            using var lease = await EnterAsync(arguments, cancellationToken).ConfigureAwait(false);
            return await Executor.ExecuteBinaryAsync(request, cancellationToken).ConfigureAwait(false);
        }

        public async Task<GitCommandResult> RunToStreamAsync(
            IReadOnlyList<string> arguments,
            Stream destination,
            bool throwOnNonZeroExitCode = true,
            CancellationToken cancellationToken = default)
        {
            var request = new GitCommandRequest(
                arguments,
                WorkingDirectory,
                throwOnNonZeroExitCode: throwOnNonZeroExitCode);

            using var lease = await EnterAsync(arguments, cancellationToken).ConfigureAwait(false);
            return await Executor.ExecuteToStreamAsync(request, destination, cancellationToken).ConfigureAwait(false);
        }

        public async IAsyncEnumerable<string> StreamLinesAsync(
            IReadOnlyList<string> arguments,
            bool throwOnNonZeroExitCode = true,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var request = new GitCommandRequest(
                arguments,
                WorkingDirectory,
                throwOnNonZeroExitCode: throwOnNonZeroExitCode);

            using var lease = await EnterAsync(arguments, cancellationToken).ConfigureAwait(false);
            await foreach (var line in Executor.StreamLinesAsync(request, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                yield return line;
            }
        }

        public static GitException CreateClassifiedException(GitCommandResult result, IReadOnlyList<string> arguments)
        {
            return GitExceptionClassifier.ClassifyCommand(result.ExitCode, result.StandardOutput, result.StandardError, arguments);
        }

        public static GitException CreateClassifiedException(GitBinaryCommandResult result, IReadOnlyList<string> arguments)
        {
            return GitExceptionClassifier.ClassifyCommand(result.ExitCode, string.Empty, result.StandardError, arguments);
        }
    }
}
