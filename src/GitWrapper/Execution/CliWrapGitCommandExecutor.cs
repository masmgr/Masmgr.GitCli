using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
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
            var bufferTarget = PipeTarget.ToStringBuilder(stderrBuilder, Utf8NoBom);
            if (progress == null)
            {
                return bufferTarget;
            }

            var progressTarget = PipeTarget.ToDelegate(line =>
            {
                if (GitProgressParser.TryParse(line, out var parsed) && parsed != null)
                {
                    progress.Report(parsed);
                }
            }, Utf8NoBom);

            return PipeTarget.Merge(bufferTarget, progressTarget);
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

        private async Task<T> RunWithTimeoutAsync<T>(
            GitCommandRequest request,
            Func<CancellationToken, Task<T>> action,
            CancellationToken cancellationToken)
        {
            var effectiveTimeout = request.Timeout ?? DefaultTimeout;
            CancellationTokenSource? timeoutCts = null;
            var effectiveToken = cancellationToken;

            if (effectiveTimeout.HasValue && effectiveTimeout.Value > TimeSpan.Zero)
            {
                timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(effectiveTimeout.Value);
                effectiveToken = timeoutCts.Token;
            }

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
            finally
            {
                timeoutCts?.Dispose();
            }
        }
    }
}
