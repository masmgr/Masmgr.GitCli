using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using GitWrapper.Exceptions;

namespace GitWrapper.Execution
{
    /// <summary>
    /// Executes Git CLI commands using CliWrap with UTF-8 encoding, safe argument escaping,
    /// deterministic localization, and secure credential scoping.
    /// </summary>
    public sealed class CliWrapGitCommandExecutor : IGitCommandExecutor
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public string GitExecutablePath { get; }

        public TimeSpan? DefaultTimeout { get; }

        public CliWrapGitCommandExecutor(string? gitExecutablePath = null, TimeSpan? defaultTimeout = null)
        {
            GitExecutablePath = GitExecutableResolver.Resolve(gitExecutablePath);
            DefaultTimeout = defaultTimeout;
        }

        public async Task<GitCommandResult> ExecuteAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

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

            using var credentialScope = request.Credentials?.ApplyToEnvironment(env);

            var command = Cli.Wrap(GitExecutablePath)
                .WithArguments(args =>
                {
                    // Enforce UTF-8 output and unquoted non-ASCII paths across platforms.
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

            var effectiveTimeout = request.Timeout ?? DefaultTimeout;
            CancellationTokenSource? timeoutCts = null;
            CancellationToken effectiveToken = cancellationToken;

            if (effectiveTimeout.HasValue && effectiveTimeout.Value > TimeSpan.Zero)
            {
                timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(effectiveTimeout.Value);
                effectiveToken = timeoutCts.Token;
            }

            try
            {
                var buffered = await command
                    .ExecuteBufferedAsync(Utf8NoBom, Utf8NoBom, effectiveToken)
                    .ConfigureAwait(false);

                var result = new GitCommandResult(
                    buffered.ExitCode,
                    buffered.StandardOutput,
                    buffered.StandardError,
                    buffered.RunTime);

                if (request.ThrowOnNonZeroExitCode && !result.IsSuccess)
                {
                    var commandDisplay = GitCommandSanitizer.FormatCommandForDisplay(request.Arguments);
                    throw GitExceptionClassifier.Classify(
                        result.ExitCode,
                        GitCommandSanitizer.SanitizeText(result.StandardOutput),
                        GitCommandSanitizer.SanitizeText(result.StandardError),
                        commandDisplay);
                }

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
            finally
            {
                timeoutCts?.Dispose();
            }
        }
    }
}
