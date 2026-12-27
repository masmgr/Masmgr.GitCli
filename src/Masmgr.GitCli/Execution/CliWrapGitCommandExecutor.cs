using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Internal;

namespace Masmgr.GitCli.Execution
{
    /// <summary>
    /// Executes Git CLI commands using CliWrap with UTF-8 encoding, safe argument escaping,
    /// deterministic localization, binary streaming support, progress reporting, command tracing, and secure credential scoping.
    /// </summary>
    public sealed class CliWrapGitCommandExecutor : IGitCommandExecutor, IGitOutputReader
    {
        /// <summary>Gets the resolved path to the <c>git</c> executable.</summary>
        public string GitExecutablePath { get; }

        /// <summary>Gets the optional default command timeout.</summary>
        public TimeSpan? DefaultTimeout { get; }

        /// <summary>Gets the optional command trace callback.</summary>
        public Action<GitCommandTrace>? CommandTracer { get; }

        /// <summary>
        /// Initializes a new instance of <see cref="CliWrapGitCommandExecutor"/>.
        /// </summary>
        /// <param name="gitExecutablePath">Optional explicit path to the <c>git</c> executable.</param>
        /// <param name="defaultTimeout">Optional default timeout applied when a request does not specify one.</param>
        /// <param name="commandTracer">Optional callback invoked after each Git command finishes.</param>
        public CliWrapGitCommandExecutor(
            string? gitExecutablePath = null,
            TimeSpan? defaultTimeout = null,
            Action<GitCommandTrace>? commandTracer = null)
        {
            GitExecutablePath = GitExecutableResolver.Resolve(gitExecutablePath);
            DefaultTimeout = defaultTimeout;
            CommandTracer = commandTracer;
        }

        /// <inheritdoc />
        public async Task<GitCommandResult> ExecuteAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNull(request, nameof(request));

            return await ExecutePipeAsync(request, null, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<GitBinaryCommandResult> ExecuteBinaryAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNull(request, nameof(request));

            using var stdout = new MemoryStream();
            var result = await ExecutePipeAsync(request, PipeTarget.ToStream(stdout), cancellationToken).ConfigureAwait(false);
            return new GitBinaryCommandResult(result.ExitCode, stdout.ToArray(), result.StandardError, result.Duration);
        }

        /// <inheritdoc />
        public Task<GitCommandResult> ExecuteToStreamAsync(
            GitCommandRequest request,
            Stream standardOutputDestination,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNull(request, nameof(request));
            Guard.NotNull(standardOutputDestination, nameof(standardOutputDestination));
            return ExecutePipeAsync(request, PipeTarget.ToStream(standardOutputDestination), cancellationToken);
        }

        Task IGitOutputReader.ReadOutputAsync(GitCommandRequest request, Func<Stream, CancellationToken, Task> read,
            CancellationToken cancellationToken) =>
            ExecutePipeAsync(request, PipeTarget.Create(read), cancellationToken);

        private async Task<GitCommandResult> ExecutePipeAsync(
            GitCommandRequest request, PipeTarget? target, CancellationToken cancellationToken)
        {
            using var invocation = new GitCommandInvocation(this, request, cancellationToken);
            try
            {
                var result = await CliWrapOutput.CaptureAsync(invocation.Command, target, request.Progress, invocation.Token).ConfigureAwait(false);
                Complete(request, result);
                return result;
            }
            catch (Win32Exception ex)
            {
                throw new GitNotFoundException($"Failed to start git executable '{GitExecutablePath}'.", ex);
            }
            catch (OperationCanceledException) when (invocation.TimedOut)
            {
                throw invocation.CreateTimeoutException();
            }
        }

        /// <inheritdoc />
        public IAsyncEnumerable<string> StreamLinesAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default) =>
            CliWrapOutput.StreamLinesAsync(this, Guard.NotNull(request, nameof(request)), cancellationToken);

        private void EmitTrace(GitCommandRequest request, int exitCode, TimeSpan duration)
        {
            if (CommandTracer == null)
            {
                return;
            }

            var display = GitCommandSanitizer.FormatCommandForDisplay(request.Arguments);
            CommandTracer(new GitCommandTrace(display, request.WorkingDirectory, exitCode, duration));
        }

        internal void Complete(GitCommandRequest request, GitCommandResult result)
        {
            EmitTrace(request, result.ExitCode, result.Duration);
            if (request.ThrowOnNonZeroExitCode && !result.IsSuccess)
            {
                throw GitExceptionClassifier.ClassifyCommand(
                    result.ExitCode, result.StandardOutput, result.StandardError, request.Arguments);
            }
        }
    }
}
