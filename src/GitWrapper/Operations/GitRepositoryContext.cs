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
        public string WorkingDirectory { get; }

        public IGitCommandExecutor Executor { get; }

        public GitCredentials? DefaultCredentials { get; }

        public GitRepositoryContext(
            string workingDirectory,
            IGitCommandExecutor executor,
            GitCredentials? defaultCredentials,
            int maxConcurrentReads = 4)
        {
            WorkingDirectory = Guard.NotNull(workingDirectory, nameof(workingDirectory));
            Executor = Guard.NotNull(executor, nameof(executor));
            DefaultCredentials = defaultCredentials;
            _gate = new RepositoryGate(workingDirectory, maxConcurrentReads);
        }

        // Only used inside a lease for a compound operation. Do not flow lock ownership
        // through AsyncLocal: callbacks and unrelated child tasks must still coordinate.
        private GitRepositoryContext(GitRepositoryContext parent)
        {
            WorkingDirectory = parent.WorkingDirectory;
            Executor = parent.Executor;
            DefaultCredentials = parent.DefaultCredentials;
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

        internal async Task<FileStream?> EnterAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            if (_gate == null)
            {
                return null;
            }
            return await _gate.EnterAsync(!RepositoryGate.IsRead(arguments), token).ConfigureAwait(false);
        }

        public async Task<GitCommandResult> RunAsync(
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

            using var lease = await EnterAsync(arguments, cancellationToken).ConfigureAwait(false);
            return await Executor.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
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
            return GitExceptionClassifier.Classify(
                result.ExitCode,
                GitCommandSanitizer.SanitizeText(result.StandardOutput),
                GitCommandSanitizer.SanitizeText(result.StandardError),
                GitCommandSanitizer.FormatCommandForDisplay(arguments));
        }

        public static GitException CreateClassifiedException(GitBinaryCommandResult result, IReadOnlyList<string> arguments)
        {
            return GitExceptionClassifier.Classify(
                result.ExitCode,
                string.Empty,
                GitCommandSanitizer.SanitizeText(result.StandardError),
                GitCommandSanitizer.FormatCommandForDisplay(arguments));
        }

        public static void AppendFastForwardStrategy(List<string> args, FastForwardStrategy strategy)
        {
            switch (strategy)
            {
                case FastForwardStrategy.FastForwardOnly:
                    args.Add("--ff-only");
                    break;
                case FastForwardStrategy.NoFastForward:
                    args.Add("--no-ff");
                    break;
            }
        }

        public static Dictionary<string, string?> BuildSignatureEnv(Signature? author, Signature? committer)
        {
            var env = new Dictionary<string, string?>(StringComparer.Ordinal);
            if (author != null)
            {
                env["GIT_AUTHOR_NAME"] = author.Name;
                env["GIT_AUTHOR_EMAIL"] = author.Email;
                env["GIT_AUTHOR_DATE"] = author.When.ToString("O");
            }

            if (committer != null)
            {
                env["GIT_COMMITTER_NAME"] = committer.Name;
                env["GIT_COMMITTER_EMAIL"] = committer.Email;
                env["GIT_COMMITTER_DATE"] = committer.When.ToString("O");
            }

            return env;
        }
    }
}
