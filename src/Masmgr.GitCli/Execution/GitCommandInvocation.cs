using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using Masmgr.GitCli.Credentials;

namespace Masmgr.GitCli.Execution
{
    // Credentials and timeout live for the entire command, including lazy enumeration.
    internal sealed class GitCommandInvocation : IDisposable
    {
        internal static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly CancellationTokenSource _force = new CancellationTokenSource();
        private readonly CancellationTokenRegistration _registration;
        internal CancellationToken ForceToken => _force.Token;
        private readonly CancellationTokenSource? _timeoutSource;
        private readonly CancellationToken _callerToken;
        private readonly TimeSpan? _timeout;

        internal Command Command { get; }
        internal CancellationToken Token => _timeoutSource?.Token ?? _callerToken;
        internal bool TimedOut => _timeoutSource?.IsCancellationRequested == true && !_callerToken.IsCancellationRequested;

        internal static async Task<GitCommandInvocation> CreateAsync(CliWrapGitCommandExecutor executor,
            GitCommandRequest request, CancellationToken callerToken)
        {
            callerToken.ThrowIfCancellationRequested();
            var timeout = request.Timeout ?? executor.DefaultTimeout;
            var deadline = CreateTimeoutSource(timeout, callerToken);
            var token = deadline?.Token ?? callerToken;
            try
            {
                var origin = await HttpCredentialScope.ResolveAsync(executor, request, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return new GitCommandInvocation(executor, request, origin, deadline, callerToken);
            }
            catch (OperationCanceledException) when (deadline?.IsCancellationRequested == true && !callerToken.IsCancellationRequested)
            {
                deadline.Dispose();
                throw TimeoutError(timeout!.Value);
            }
            catch
            {
                deadline?.Dispose();
                throw;
            }
        }

        private GitCommandInvocation(CliWrapGitCommandExecutor executor, GitCommandRequest request, string? origin,
            CancellationTokenSource? deadline, CancellationToken callerToken)
        {
            _callerToken = callerToken;
            _timeout = request.Timeout ?? executor.DefaultTimeout;
            var env = BuildEnvironment(request.EnvironmentVariables);
            env.Remove("MASMGR_HTTP_ORIGIN");
            if (origin != null)
            {
                env["MASMGR_HTTP_ORIGIN"] = origin;
            }
            request.Credentials?.ApplyToEnvironment(env);
            try
            {
                Command = BuildCommand(executor.GitExecutablePath, request, env);
                _timeoutSource = deadline;
                _registration = Token.Register(() => _force.CancelAfter(TimeSpan.FromSeconds(1)));
            }
            catch
            {
                _force.Dispose();
                throw;
            }
        }

        internal TimeoutException CreateTimeoutException() => TimeoutError(_timeout!.Value);

        private static TimeoutException TimeoutError(TimeSpan timeout) =>
            new TimeoutException($"Git command timed out after {timeout.TotalSeconds:F1} seconds.");

        public void Dispose()
        {
            _registration.Dispose();
            _force.Dispose();
            _timeoutSource?.Dispose();
        }

        private static Dictionary<string, string?> BuildEnvironment(IReadOnlyDictionary<string, string?>? overrides)
        {
            var env = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["GIT_TERMINAL_PROMPT"] = "0",
                ["LC_ALL"] = "C",
                ["LANG"] = "C"
            };

            if (overrides != null)
            {
                foreach (var kvp in overrides)
                {
                    env[kvp.Key] = kvp.Value;
                }
            }

            return env;
        }

        private static Command BuildCommand(string executable, GitCommandRequest request, Dictionary<string, string?> env)
        {
            var command = Cli.Wrap(executable)
                .WithArguments(args =>
                {
                    args.Add("-c").Add("core.quotepath=false");
                    args.Add("-c").Add("i18n.logOutputEncoding=utf-8");
                    args.Add("-c").Add("i18n.commitEncoding=utf-8");
                    args.Add("-c").Add("color.ui=false");

                    if (request.Credentials != null)
                    {
                        args.Add("-c").Add("credential.helper=");
                        if (request.Credentials is UsernamePasswordCredentials && env.ContainsKey("MASMGR_HTTP_ORIGIN"))
                        {
                            args.Add("-c").Add(HttpCredentialScope.Helper);
                        }
                    }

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
