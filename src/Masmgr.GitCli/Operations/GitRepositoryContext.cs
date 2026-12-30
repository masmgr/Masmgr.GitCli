using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Operations
{
    internal sealed class GitRepositoryContext
    {
        private readonly RepositoryState _state;
        private readonly Lease? _lease;

        private IGitCommandExecutor Executor => _state.Settings.Executor;

        public string WorkingDirectory => _state.WorkingDirectory;

        public GitCredentials? DefaultCredentials => _state.Settings.DefaultCredentials;

        internal bool HasWorkTree => _state.Location?.WorkTree != null;

        internal bool SupportsStreamingReads => Executor is IGitOutputReader;

        internal BlobReadBudget CreateReadBudget(bool batch) => _state.Settings.CreateReadBudget(batch);

        internal static GitRepositoryContext ForRepository(RepositoryLocation location, RepositorySettings settings) =>
            new GitRepositoryContext(new RepositoryState(location.WorkingDirectory, settings, location));

        internal static GitRepositoryContext ForDiscovery(string path, RepositorySettings settings) =>
            new GitRepositoryContext(new RepositoryState(RepositoryPaths.WorkingRoot(path), settings, location: null));

        // Keep lock ownership explicit. Callbacks and unrelated child tasks must still coordinate.
        private GitRepositoryContext(RepositoryState state, Lease? lease = null)
        {
            _state = state;
            _lease = lease;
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
                Context = new GitRepositoryContext(parent._state, this);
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

            // A binary result may borrow the executor's array. The caller must consume it
            // before releasing this lease.
            internal Task<GitBinaryCommandResult> ReadBinaryAsync(IReadOnlyList<string> arguments, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                EnsureAccess(RepositoryAccess.Read);
                var request = Context.CreateRequest(arguments, throwOnNonZeroExitCode: false);
                return Context.Executor.ExecuteBinaryAsync(request, token);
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

        // Initialization needs the destination lock before a HEAD exists.
        internal Task<Lease> AcquireInitializationAsync(CancellationToken token) =>
            AcquireAsync(RepositoryAccess.Exclusive, token, requireRepository: false);

        private async Task<Lease> AcquireAsync(RepositoryAccess access, CancellationToken token, bool requireRepository = true)
        {
            var handle = await EnterAsync(access, token, requireRepository).ConfigureAwait(false);
            return new Lease(handle, this, access);
        }

        private async Task<FileStream?> EnterAsync(RepositoryAccess access, CancellationToken token, bool requireRepository = true)
        {
            if (_lease != null)
            {
                token.ThrowIfCancellationRequested();
                _lease.EnsureAccess(access);
                return null;
            }
            var handle = await _state.Gate.EnterAsync(access, token).ConfigureAwait(false);
            try
            {
                // Custom executors can represent repositories outside the local filesystem.
                if (requireRepository && Executor is CliWrapGitCommandExecutor)
                {
                    _state.Location?.EnsureAvailable();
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
            IProgress<GitProgress>? progress = null,
            CredentialTarget? target = null) =>
            RepositoryCommand.Create(arguments, WorkingDirectory, standardInput, environmentVariables,
                credentials, throwOnNonZeroExitCode, progress, location: _state.Location, target: target);

        internal Task<GitCommandResult> QueryAsync(
            IReadOnlyList<string> arguments,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            CredentialTarget? target = null,
            CancellationToken cancellationToken = default) =>
            ExecuteAsync(CreateRequest(arguments, environmentVariables: environmentVariables, credentials: credentials,
                throwOnNonZeroExitCode: throwOnNonZeroExitCode, target: target), RepositoryAccess.Read, cancellationToken);

        internal Task<GitCommandResult> RunExclusiveAsync(
            IReadOnlyList<string> arguments,
            string? standardInput = null,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            IProgress<GitProgress>? progress = null,
            CredentialTarget? target = null,
            CancellationToken cancellationToken = default) =>
            ExecuteAsync(CreateRequest(arguments, standardInput, environmentVariables, credentials, throwOnNonZeroExitCode, progress, target),
                RepositoryAccess.Exclusive, cancellationToken);

        // Discovery runs in the starting directory. Init and clone run outside the new repository.
        internal async Task<GitCommandResult> ExecuteSetupAsync(GitCommandRequest request, RepositoryAccess access,
            CancellationToken cancellationToken)
        {
            using var handle = await EnterAsync(access, cancellationToken, requireRepository: false).ConfigureAwait(false);
            return await Executor.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        }

        private async Task<GitCommandResult> ExecuteAsync(GitCommandRequest request, RepositoryAccess access,
            CancellationToken cancellationToken)
        {
            using var handle = await EnterAsync(access, cancellationToken).ConfigureAwait(false);
            return await Executor.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        }

        internal async Task<string> DecodeOutputAsync(IReadOnlyList<string> arguments,
            Func<byte[], string> decode, CancellationToken token)
        {
            using var lease = await AcquireReadAsync(token).ConfigureAwait(false);
            var result = await lease.ReadBinaryAsync(arguments, token).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                throw CreateClassifiedException(result, arguments);
            }
            return decode(result.StandardOutput);
        }

        internal async Task ReadOutputAsync(IReadOnlyList<string> arguments, string standardInput,
            Func<Stream, CancellationToken, Task> read, CancellationToken cancellationToken)
        {
            var request = CreateRequest(arguments, standardInput);
            using var handle = await EnterAsync(RepositoryAccess.Read, cancellationToken).ConfigureAwait(false);
            if (Executor is IGitOutputReader reader)
            {
                await reader.ReadOutputAsync(request, read, cancellationToken).ConfigureAwait(false);
                return;
            }

            // Hold the same slot while consuming buffered output, including suspended callbacks.
            var result = await Executor.ExecuteBinaryAsync(request, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                throw CreateClassifiedException(result, arguments);
            }
            using var buffer = new MemoryStream(result.StandardOutput, writable: false);
            await read(buffer, cancellationToken).ConfigureAwait(false);
        }

        internal async Task<GitCommandResult> ReadToStreamAsync(
            IReadOnlyList<string> arguments,
            Stream destination,
            bool throwOnNonZeroExitCode = true,
            CancellationToken cancellationToken = default)
        {
            var request = CreateRequest(arguments, throwOnNonZeroExitCode: throwOnNonZeroExitCode);

            using var lease = await EnterAsync(RepositoryAccess.Read, cancellationToken).ConfigureAwait(false);
            return await Executor.ExecuteToStreamAsync(request, destination, cancellationToken).ConfigureAwait(false);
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
