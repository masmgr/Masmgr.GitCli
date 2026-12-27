using System;
using System.Collections.Generic;
using System.IO;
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
        private readonly RepositoryGate _gate;
        private readonly RepositoryLocation? _location;
        private readonly Lease? _lease;
        private readonly IGitCommandExecutor _executor;
        private readonly long? _maxBlobSizeBytes;
        private readonly long? _maxBatchSizeBytes;

        internal BlobReadBudget CreateReadBudget(bool batch) =>
            new BlobReadBudget(_maxBlobSizeBytes, batch ? _maxBatchSizeBytes : null);

        public string WorkingDirectory { get; }

        internal bool SupportsStreamingReads => _executor is IGitOutputReader;

        public GitCredentials? DefaultCredentials { get; }

        internal static GitRepositoryContext ForRepository(RepositoryLocation location, GitRepositoryOptions? options) =>
            Create(location.WorkingDirectory, options, location);

        internal static GitRepositoryContext ForDiscovery(string path, GitRepositoryOptions? options) =>
            Create(RepositoryPaths.WorkingRoot(path), options, null);

        private static GitRepositoryContext Create(string root, GitRepositoryOptions? options, RepositoryLocation? location) =>
            new GitRepositoryContext(root, GitExecutorFactory.Create(options), options?.DefaultCredentials,
                options?.MaxConcurrentReads ?? GitRepositoryOptions.DefaultMaxConcurrentReads,
                options?.MaxBlobSizeBytes, options?.MaxBatchSizeBytes, location);

        public GitRepositoryContext(
            string workingDirectory,
            IGitCommandExecutor executor,
            GitCredentials? defaultCredentials,
            int maxConcurrentReads = GitRepositoryOptions.DefaultMaxConcurrentReads,
            long? maxBlobSizeBytes = null,
            long? maxBatchSizeBytes = null,
            RepositoryLocation? location = null)
        {
            WorkingDirectory = Guard.NotNull(workingDirectory, nameof(workingDirectory));
            _executor = Guard.NotNull(executor, nameof(executor));
            DefaultCredentials = defaultCredentials;
            _maxBlobSizeBytes = maxBlobSizeBytes < 0 ? throw new ArgumentOutOfRangeException(nameof(maxBlobSizeBytes)) : maxBlobSizeBytes;
            _maxBatchSizeBytes = maxBatchSizeBytes < 0 ? throw new ArgumentOutOfRangeException(nameof(maxBatchSizeBytes)) : maxBatchSizeBytes;
            _location = location;
            _gate = new RepositoryGate(RepositoryPaths.LockIdentity(workingDirectory, location?.GitDirectory), maxConcurrentReads);
        }

        // Only used inside a lease for a compound operation. Do not flow lock ownership
        // through AsyncLocal: callbacks and unrelated child tasks must still coordinate.
        private GitRepositoryContext(GitRepositoryContext parent, Lease lease)
        {
            WorkingDirectory = parent.WorkingDirectory;
            _executor = parent._executor;
            _gate = parent._gate;
            _location = parent._location;
            _lease = lease;
            DefaultCredentials = parent.DefaultCredentials;
            _maxBlobSizeBytes = parent._maxBlobSizeBytes;
            _maxBatchSizeBytes = parent._maxBatchSizeBytes;
        }

        internal sealed class Lease : IDisposable
        {
            private readonly FileStream? _handle;
            private readonly Lease? _parent;
            private readonly RepositoryAccess _access;
            private bool _disposed;

            internal GitRepositoryContext Context { get; }

            internal Lease(FileStream? handle, GitRepositoryContext parent, RepositoryAccess access)
            {
                _handle = handle;
                _parent = parent._lease;
                _access = access;
                Context = new GitRepositoryContext(parent, this);
            }

            internal void EnsureAccess(RepositoryAccess requested)
            {
#if NET10_0_OR_GREATER
                ObjectDisposedException.ThrowIf(_disposed, this);
#else
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(Lease));
                }
#endif
                if (_access == RepositoryAccess.Read && requested == RepositoryAccess.Exclusive)
                {
                    throw new InvalidOperationException("Cannot run an exclusive command under a read lease.");
                }
                _parent?.EnsureAccess(requested);
            }

            public void Dispose()
            {
                _disposed = true;
                _handle?.Dispose();
            }
        }

        internal Task<Lease> AcquireReadAsync(CancellationToken token) =>
            AcquireAsync(RepositoryAccess.Read, token);

        internal Task<Lease> AcquireExclusiveAsync(CancellationToken token) =>
            AcquireAsync(RepositoryAccess.Exclusive, token);

        private async Task<Lease> AcquireAsync(RepositoryAccess access, CancellationToken token)
        {
            var handle = await EnterAsync(access, token).ConfigureAwait(false);
            return new Lease(handle, this, access);
        }

        private async Task<FileStream?> EnterAsync(RepositoryAccess access, CancellationToken token)
        {
            if (_lease != null)
            {
                token.ThrowIfCancellationRequested();
                _lease.EnsureAccess(access);
                return null;
            }
            var handle = await _gate.EnterAsync(access, token).ConfigureAwait(false);
            try
            {
                // Custom executors can represent repositories outside the local filesystem.
                if (_executor is CliWrapGitCommandExecutor)
                {
                    _location?.EnsureAvailable();
                }
                return handle;
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        // All output modes target the same repository, including commands under a nested lease.
        private GitCommandRequest CreateRequest(
            IReadOnlyList<string> arguments,
            string? standardInput = null,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            IProgress<GitProgress>? progress = null) =>
            RepositoryCommand.Create(arguments, WorkingDirectory, standardInput, environmentVariables,
                credentials, throwOnNonZeroExitCode, progress, location: _location);

        internal Task<GitCommandResult> QueryAsync(
            IReadOnlyList<string> arguments,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            CancellationToken cancellationToken = default) =>
            ExecuteAsync(CreateRequest(arguments, environmentVariables: environmentVariables, credentials: credentials,
                throwOnNonZeroExitCode: throwOnNonZeroExitCode), RepositoryAccess.Read, cancellationToken);

        internal Task<GitCommandResult> RunExclusiveAsync(
            IReadOnlyList<string> arguments,
            string? standardInput = null,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            IProgress<GitProgress>? progress = null,
            CancellationToken cancellationToken = default) =>
            ExecuteAsync(CreateRequest(arguments, standardInput, environmentVariables, credentials, throwOnNonZeroExitCode, progress),
                RepositoryAccess.Exclusive, cancellationToken);

        // Discovery runs in the starting directory. Init and clone run outside the new repository.
        internal async Task<GitCommandResult> ExecuteSetupAsync(GitCommandRequest request, RepositoryAccess access,
            CancellationToken cancellationToken)
        {
            using var handle = await _gate.EnterAsync(access, cancellationToken).ConfigureAwait(false);
            return await _executor.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        }

        private async Task<GitCommandResult> ExecuteAsync(GitCommandRequest request, RepositoryAccess access,
            CancellationToken cancellationToken)
        {
            using var handle = await EnterAsync(access, cancellationToken).ConfigureAwait(false);
            return await _executor.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        }

        internal async Task ReadOutputAsync(IReadOnlyList<string> arguments, string standardInput,
            Func<Stream, CancellationToken, Task> read, CancellationToken cancellationToken)
        {
            if (_executor is IGitOutputReader reader)
            {
                var request = CreateRequest(arguments, standardInput);
                using var handle = await EnterAsync(RepositoryAccess.Read, cancellationToken).ConfigureAwait(false);
                await reader.ReadOutputAsync(request, read, cancellationToken).ConfigureAwait(false);
                return;
            }

            // Custom executors complete the command before their buffered output is consumed.
            var result = await ReadBinaryAsync(arguments, standardInput, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                throw CreateClassifiedException(result, arguments);
            }
            using var buffer = new MemoryStream(result.StandardOutput, writable: false);
            await read(buffer, cancellationToken).ConfigureAwait(false);
        }

        internal async Task<GitBinaryCommandResult> ReadBinaryAsync(
            IReadOnlyList<string> arguments,
            string? standardInput = null,
            bool throwOnNonZeroExitCode = true,
            CancellationToken cancellationToken = default)
        {
            var request = CreateRequest(arguments, standardInput, throwOnNonZeroExitCode: throwOnNonZeroExitCode);

            using var lease = await EnterAsync(RepositoryAccess.Read, cancellationToken).ConfigureAwait(false);
            return await _executor.ExecuteBinaryAsync(request, cancellationToken).ConfigureAwait(false);
        }

        internal async Task<GitCommandResult> ReadToStreamAsync(
            IReadOnlyList<string> arguments,
            Stream destination,
            bool throwOnNonZeroExitCode = true,
            CancellationToken cancellationToken = default)
        {
            var request = CreateRequest(arguments, throwOnNonZeroExitCode: throwOnNonZeroExitCode);

            using var lease = await EnterAsync(RepositoryAccess.Read, cancellationToken).ConfigureAwait(false);
            return await _executor.ExecuteToStreamAsync(request, destination, cancellationToken).ConfigureAwait(false);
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
