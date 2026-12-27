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

            var env = BuildEnvironment(request);
            using var credentialScope = request.Credentials?.ApplyToEnvironment(env);
            var command = BuildCommand(request, env);

            return await RunWithTimeoutAsync(
                request,
                async token =>
                {
                    GitCommandResult result;
                    if (request.Progress != null)
                    {
                        result = await ExecuteTextWithProgressAsync(command, request.Progress, token).ConfigureAwait(false);
                    }
                    else
                    {
                        var buffered = await command
                            .ExecuteBufferedAsync(Utf8NoBom, Utf8NoBom, token)
                            .ConfigureAwait(false);
                        result = new GitCommandResult(buffered.ExitCode, buffered.StandardOutput, buffered.StandardError, buffered.RunTime);
                    }

                    EmitTrace(request, result.ExitCode, result.Duration);

                    if (request.ThrowOnNonZeroExitCode && !result.IsSuccess)
                    {
                        ThrowClassifiedFailure(result.ExitCode, result.StandardOutput, result.StandardError, request.Arguments);
                    }

                    return result;
                },
                cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<GitBinaryCommandResult> ExecuteBinaryAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNull(request, nameof(request));

            var env = BuildEnvironment(request);
            using var credentialScope = request.Credentials?.ApplyToEnvironment(env);

            using var stdoutStream = new MemoryStream();
            var stderrBuilder = new StringBuilder();

            var command = BuildCommand(request, env)
                .WithStandardOutputPipe(PipeTarget.ToStream(stdoutStream))
                .WithStandardErrorPipe(BuildStderrPipe(stderrBuilder, request.Progress));

            return await RunWithTimeoutAsync(
                request,
                async token =>
                {
                    var execResult = await command.ExecuteAsync(token).ConfigureAwait(false);
                    var stderr = stderrBuilder.ToString();
                    var result = new GitBinaryCommandResult(
                        execResult.ExitCode,
                        stdoutStream.ToArray(),
                        stderr,
                        execResult.RunTime);

                    EmitTrace(request, result.ExitCode, result.Duration);

                    if (request.ThrowOnNonZeroExitCode && !result.IsSuccess)
                    {
                        ThrowClassifiedFailure(result.ExitCode, string.Empty, result.StandardError, request.Arguments);
                    }

                    return result;
                },
                cancellationToken).ConfigureAwait(false);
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
            GitCommandRequest request, PipeTarget target, CancellationToken cancellationToken)
        {
            var env = BuildEnvironment(request);
            using var credentialScope = request.Credentials?.ApplyToEnvironment(env);

            var stderrBuilder = new StringBuilder();
            var command = BuildCommand(request, env)
                .WithStandardOutputPipe(target)
                .WithStandardErrorPipe(BuildStderrPipe(stderrBuilder, request.Progress));

            return await RunWithTimeoutAsync(
                request,
                async token =>
                {
                    var execResult = await command.ExecuteAsync(token).ConfigureAwait(false);
                    var stderr = stderrBuilder.ToString();
                    var result = new GitCommandResult(execResult.ExitCode, string.Empty, stderr, execResult.RunTime);

                    EmitTrace(request, result.ExitCode, result.Duration);

                    if (request.ThrowOnNonZeroExitCode && !result.IsSuccess)
                    {
                        ThrowClassifiedFailure(result.ExitCode, string.Empty, result.StandardError, request.Arguments);
                    }

                    return result;
                },
                cancellationToken).ConfigureAwait(false);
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

            var stderrBuilder = new StringBuilder();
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
                        stderrBuilder.AppendLine(stdErr.Text);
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
                ThrowClassifiedFailure(exitCode, string.Empty, stderrBuilder.ToString(), request.Arguments);
            }
        }

        private static async Task<GitCommandResult> ExecuteTextWithProgressAsync(
            Command command,
            IProgress<GitProgress> progress,
            CancellationToken cancellationToken)
        {
            var stdoutBuilder = new StringBuilder();
            var stderrBuilder = new StringBuilder();

            var configured = command
                .WithStandardOutputPipe(PipeTarget.ToStringBuilder(stdoutBuilder, Utf8NoBom))
                .WithStandardErrorPipe(BuildStderrPipe(stderrBuilder, progress));

            var execResult = await configured.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            return new GitCommandResult(
                execResult.ExitCode,
                stdoutBuilder.ToString(),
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

        private static void ThrowClassifiedFailure(
            int exitCode,
            string standardOutput,
            string standardError,
            IReadOnlyList<string> arguments)
        {
            throw GitExceptionClassifier.Classify(
                exitCode,
                GitCommandSanitizer.SanitizeText(standardOutput),
                GitCommandSanitizer.SanitizeText(standardError),
                GitCommandSanitizer.FormatCommandForDisplay(arguments));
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

        private Command BuildCommand(GitCommandRequest request, IDictionary<string, string?> env)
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
                .WithEnvironmentVariables((IReadOnlyDictionary<string, string?>)env)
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

        private async Task<T> RunWithTimeoutAsync<T>(
            GitCommandRequest request,
            Func<CancellationToken, Task<T>> action,
            CancellationToken cancellationToken)
        {
            var effectiveTimeout = request.Timeout ?? DefaultTimeout;
            using var timeoutCts = CreateTimeoutSource(effectiveTimeout, cancellationToken);
            var effectiveToken = timeoutCts?.Token ?? cancellationToken;

            try
            {
                return await action(effectiveToken).ConfigureAwait(false);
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
    }
}
