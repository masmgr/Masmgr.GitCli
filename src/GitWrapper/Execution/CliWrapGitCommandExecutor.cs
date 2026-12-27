using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using CliWrap.EventStream;
using GitWrapper.Exceptions;
using GitWrapper.Internal;
using GitWrapper.Parsers;

namespace GitWrapper.Execution
{
    /// <summary>
    /// Executes Git CLI commands using CliWrap with UTF-8 encoding, safe argument escaping,
    /// deterministic localization, binary streaming support, progress reporting, command tracing, and secure credential scoping.
    /// </summary>
    public sealed class CliWrapGitCommandExecutor : IGitCommandExecutor
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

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

        internal async Task<GitCommandResult> ExecutePipeAsync(
            GitCommandRequest request, PipeTarget? target, CancellationToken cancellationToken)
        {
            var env = BuildEnvironment(request);
            using var credentialScope = request.Credentials?.ApplyToEnvironment(env);
            var command = BuildCommand(request, env);

            var effectiveTimeout = request.Timeout ?? DefaultTimeout;
            using var timeoutCts = CreateTimeoutSource(effectiveTimeout, cancellationToken);
            var effectiveToken = timeoutCts?.Token ?? cancellationToken;

            try
            {
                var result = await CaptureOutputAsync(command, target, request.Progress, effectiveToken).ConfigureAwait(false);
                Complete(request, result);
                return result;
            }
            catch (Win32Exception ex)
            {
                throw new GitNotFoundException($"Failed to start git executable '{GitExecutablePath}'.", ex);
            }
            catch (OperationCanceledException) when (timeoutCts != null && timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Git command timed out after {effectiveTimeout!.Value.TotalSeconds:F1} seconds.");
            }
        }

        /// <inheritdoc />
        public async IAsyncEnumerable<string> StreamLinesAsync(
            GitCommandRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Guard.NotNull(request, nameof(request));

            var env = BuildEnvironment(request);
            using var credentialScope = request.Credentials?.ApplyToEnvironment(env);
            var command = BuildCommand(request, env);

            StringBuilder? stderrBuilder = null;
            var sw = Stopwatch.StartNew();
            var exitCode = 0;

            var timeout = request.Timeout ?? DefaultTimeout;
            using var timeoutCts = CreateTimeoutSource(timeout, cancellationToken);
            var token = timeoutCts?.Token ?? cancellationToken;
            var events = command.ListenAsync(Utf8NoBom, Utf8NoBom, token).GetAsyncEnumerator(token);
            await using var scope = events.ConfigureAwait(false);
            while (true)
            {
                try
                {
                    if (!await events.MoveNextAsync().ConfigureAwait(false))
                    {
                        break;
                    }
                }
                catch (OperationCanceledException) when (timeoutCts?.IsCancellationRequested == true && !cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException($"Git command timed out after {timeout!.Value.TotalSeconds:F1} seconds.");
                }

                var cmdEvent = events.Current;
                switch (cmdEvent)
                {
                    case StandardOutputCommandEvent stdOut:
                        yield return stdOut.Text;
                        break;
                    case StandardErrorCommandEvent stdErr:
                        if (request.ThrowOnNonZeroExitCode)
                        {
                            (stderrBuilder ??= new StringBuilder()).AppendLine(stdErr.Text);
                        }
                        break;
                    case ExitedCommandEvent exited:
                        exitCode = exited.ExitCode;
                        break;
                }
            }

            sw.Stop();
            EmitTrace(request, exitCode, sw.Elapsed);
            if (request.ThrowOnNonZeroExitCode && exitCode != 0)
            {
                throw GitExceptionClassifier.ClassifyCommand(exitCode, string.Empty, stderrBuilder?.ToString() ?? string.Empty, request.Arguments);
            }
        }

        private static async Task<GitCommandResult> CaptureOutputAsync(
            Command command,
            PipeTarget? target,
            IProgress<GitProgress>? progress,
            CancellationToken cancellationToken)
        {
            if (target == null && progress == null)
            {
                var buffered = await command.ExecuteBufferedAsync(Utf8NoBom, Utf8NoBom, cancellationToken).ConfigureAwait(false);
                return new GitCommandResult(buffered.ExitCode, buffered.StandardOutput, buffered.StandardError, buffered.RunTime);
            }

            // Only text requests without a destination need a stdout buffer.
            var stdoutBuilder = target == null ? new StringBuilder() : null;
            var stderrBuilder = new StringBuilder();

            var configured = command
                .WithStandardOutputPipe(target ?? PipeTarget.ToStringBuilder(stdoutBuilder!, Utf8NoBom))
                .WithStandardErrorPipe(BuildStderrPipe(stderrBuilder, progress));

            var execResult = await configured.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            return new GitCommandResult(
                execResult.ExitCode,
                stdoutBuilder?.ToString() ?? string.Empty,
                stderrBuilder.ToString(),
                execResult.RunTime);
        }

        private static PipeTarget BuildStderrPipe(StringBuilder stderrBuilder, IProgress<GitProgress>? progress)
        {
            if (progress == null)
            {
                return PipeTarget.ToStringBuilder(stderrBuilder, Utf8NoBom);
            }

            // Use a single ToDelegate target instead of PipeTarget.Merge to avoid CliWrap SimplexStream.Flush() NotSupportedException on net48.
            return PipeTarget.ToDelegate(line =>
            {
                stderrBuilder.AppendLine(line);
                if (GitProgressParser.TryParse(line, out var parsed) && parsed != null)
                {
                    progress.Report(parsed);
                }
            }, Utf8NoBom);
        }

        private void EmitTrace(GitCommandRequest request, int exitCode, TimeSpan duration)
        {
            if (CommandTracer == null)
            {
                return;
            }

            var display = GitCommandSanitizer.FormatCommandForDisplay(request.Arguments);
            CommandTracer(new GitCommandTrace(display, request.WorkingDirectory, exitCode, duration));
        }

        private void Complete(GitCommandRequest request, GitCommandResult result)
        {
            EmitTrace(request, result.ExitCode, result.Duration);
            if (request.ThrowOnNonZeroExitCode && !result.IsSuccess)
            {
                throw GitExceptionClassifier.ClassifyCommand(
                    result.ExitCode, result.StandardOutput, result.StandardError, request.Arguments);
            }
        }

        private static Dictionary<string, string?> BuildEnvironment(GitCommandRequest request)
        {
            var env = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["GIT_TERMINAL_PROMPT"] = "0",
                ["LC_ALL"] = "C",
                ["LANG"] = "C"
            };

            // A status query can otherwise refresh and lock the index during concurrent reads.
            var args = request.Arguments;
            if (args.Count > 0 && (args[0] == "status" ||
                (args[0] == "--literal-pathspecs" && args.Count > 1 && args[1] == "status")))
            {
                env["GIT_OPTIONAL_LOCKS"] = "0";
            }

            if (request.EnvironmentVariables != null)
            {
                foreach (var kvp in request.EnvironmentVariables)
                {
                    env[kvp.Key] = kvp.Value;
                }
            }

            return env;
        }

        private Command BuildCommand(GitCommandRequest request, IReadOnlyDictionary<string, string?> env)
        {
            var command = Cli.Wrap(GitExecutablePath)
                .WithArguments(args =>
                {
                    args.Add("-c").Add("core.quotepath=false");
                    args.Add("-c").Add("i18n.logOutputEncoding=utf-8");
                    args.Add("-c").Add("i18n.commitEncoding=utf-8");
                    args.Add("-c").Add("color.ui=false");

                    foreach (var arg in request.Arguments)
                    {
                        args.Add(arg);
                    }
                })
                .WithEnvironmentVariables(env)
                .WithValidation(CommandResultValidation.None);

            if (!string.IsNullOrWhiteSpace(request.WorkingDirectory))
            {
                command = command.WithWorkingDirectory(request.WorkingDirectory!);
            }

            if (request.StandardInput != null)
            {
                command = command.WithStandardInputPipe(PipeSource.FromString(request.StandardInput, Utf8NoBom));
            }

            return command;
        }

        private static CancellationTokenSource? CreateTimeoutSource(TimeSpan? timeout, CancellationToken cancellationToken)
        {
            if (!timeout.HasValue || timeout.Value <= TimeSpan.Zero)
            {
                return null;
            }

            var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            source.CancelAfter(timeout.Value);
            return source;
        }
    }
}
