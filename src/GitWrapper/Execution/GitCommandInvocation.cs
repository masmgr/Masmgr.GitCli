using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using CliWrap;

namespace GitWrapper.Execution
{
    // Credentials and timeout live for the entire command, including lazy enumeration.
    internal sealed class GitCommandInvocation : IDisposable
    {
        internal static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly IDisposable? _credentials;
        private readonly CancellationTokenSource? _timeoutSource;
        private readonly CancellationToken _callerToken;
        private readonly TimeSpan? _timeout;

        internal Command Command { get; }
        internal CancellationToken Token => _timeoutSource?.Token ?? _callerToken;
        internal bool TimedOut => _timeoutSource?.IsCancellationRequested == true && !_callerToken.IsCancellationRequested;

        internal GitCommandInvocation(CliWrapGitCommandExecutor executor, GitCommandRequest request, CancellationToken callerToken)
        {
            _callerToken = callerToken;
            _timeout = request.Timeout ?? executor.DefaultTimeout;
            var env = BuildEnvironment(request);
            _credentials = request.Credentials?.ApplyToEnvironment(env);
            try
            {
                Command = BuildCommand(executor.GitExecutablePath, request, env);
                _timeoutSource = CreateTimeoutSource(_timeout, callerToken);
            }
            catch
            {
                _credentials?.Dispose();
                throw;
            }
        }

        internal TimeoutException CreateTimeoutException() =>
            new TimeoutException($"Git command timed out after {_timeout!.Value.TotalSeconds:F1} seconds.");

        public void Dispose()
        {
            _timeoutSource?.Dispose();
            _credentials?.Dispose();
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

        private static Command BuildCommand(string executable, GitCommandRequest request, IReadOnlyDictionary<string, string?> env)
        {
            var command = Cli.Wrap(executable)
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
