using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Internal;

namespace Masmgr.GitCli.Execution
{
    // A present target with no name explicitly selects the default fetch remote.
    internal readonly struct CredentialTarget(string? remote)
    {
        internal string? Remote { get; } = remote;
    }

    /// <summary>
    /// Describes a single Git CLI command invocation.
    /// </summary>
    public sealed class GitCommandRequest
    {
        /// <summary>Gets the Git subcommand and argument list.</summary>
        public IReadOnlyList<string> Arguments { get; }

        /// <summary>Gets the optional working directory for the process.</summary>
        public string? WorkingDirectory { get; }

        /// <summary>Gets the optional UTF-8 text written to standard input.</summary>
        public string? StandardInput { get; }

        /// <summary>Gets a read-only snapshot of child process overrides. A null value removes an inherited variable.</summary>
        public IReadOnlyDictionary<string, string?>? EnvironmentVariables { get; }

        /// <summary>Gets optional credentials applied to the command execution environment.</summary>
        public GitCredentials? Credentials { get; }

        /// <summary>
        /// Gets a value indicating whether non-zero exit codes throw a classified <see cref="Exceptions.GitException"/>.
        /// </summary>
        public bool ThrowOnNonZeroExitCode { get; }

        /// <summary>Gets the optional timeout for the entire request, including remote URL resolution.</summary>
        public TimeSpan? Timeout { get; }

        /// <summary>Gets an optional progress sink receiving parsed Git <c>--progress</c> stderr updates.</summary>
        public IProgress<GitProgress>? Progress { get; }

        /// <summary>Initializes a new instance of <see cref="GitCommandRequest"/>.</summary>
        /// <param name="arguments">The Git subcommand and arguments. The request keeps a read-only copy.</param>
        /// <param name="workingDirectory">Optional working directory.</param>
        /// <param name="standardInput">Optional standard input text.</param>
        /// <param name="environmentVariables">Optional child environment overrides, copied when the request is created.</param>
        /// <param name="credentials">Optional credentials for remote operations.</param>
        /// <param name="throwOnNonZeroExitCode">Whether to throw on non-zero exit codes.</param>
        /// <param name="timeout">Optional per-command timeout.</param>
        /// <param name="progress">Optional progress reporter.</param>
        /// <exception cref="ArgumentException">An argument is null or contains NUL, or the working directory contains NUL.</exception>
        public GitCommandRequest(
            IReadOnlyList<string> arguments,
            string? workingDirectory = null,
            string? standardInput = null,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            TimeSpan? timeout = null,
            IProgress<GitProgress>? progress = null)
        {
            Guard.NotNull(arguments, nameof(arguments));
            var validated = new string[arguments.Count];
            for (int i = 0; i < validated.Length; i++)
            {
                validated[i] = Guard.Argument(arguments[i], nameof(arguments));
            }

            Arguments = Array.AsReadOnly(validated);
            WorkingDirectory = workingDirectory == null ? null : Guard.Argument(workingDirectory, nameof(workingDirectory));
            StandardInput = standardInput;
            EnvironmentVariables = environmentVariables == null ? null : CopyEnvironment(environmentVariables);
            Credentials = credentials;
            ThrowOnNonZeroExitCode = throwOnNonZeroExitCode;
            Timeout = timeout;
            Progress = progress;
        }

        /// <summary>Gets the explicit credential target, or null when no remote name or URL was supplied.</summary>
        public string? CredentialTarget => Target?.Remote;

        /// <summary>Returns a copy that restricts HTTP credentials to the specified remote or URL without changing the Git arguments.</summary>
        /// <param name="remoteOrUrl">The trusted remote name or HTTP(S) URL to use for credential resolution.</param>
        /// <exception cref="ArgumentException">The target is blank or contains NUL.</exception>
        public GitCommandRequest WithCredentialTarget(string remoteOrUrl)
        {
            Guard.NotNullOrWhiteSpace(remoteOrUrl, nameof(remoteOrUrl));
            return new GitCommandRequest(new CredentialTarget(remoteOrUrl), Arguments, WorkingDirectory, StandardInput,
                EnvironmentVariables, Credentials, ThrowOnNonZeroExitCode, Progress, Timeout);
        }

        internal CredentialTarget? Target { get; }

        internal GitCommandRequest(CredentialTarget? target, IReadOnlyList<string> arguments, string? workingDirectory,
            string? standardInput, IReadOnlyDictionary<string, string?>? environmentVariables, GitCredentials? credentials,
            bool throwOnNonZeroExitCode, IProgress<GitProgress>? progress, TimeSpan? timeout = null)
            : this(arguments, workingDirectory, standardInput, environmentVariables, credentials, throwOnNonZeroExitCode, timeout, progress)
        {
            Target = target;
        }

        private static ReadOnlyDictionary<string, string?> CopyEnvironment(IReadOnlyDictionary<string, string?> variables)
        {
            var copy = new Dictionary<string, string?>(variables.Count, StringComparer.Ordinal);
            foreach (var pair in variables)
            {
                copy.Add(pair.Key, pair.Value);
            }
            return new ReadOnlyDictionary<string, string?>(copy);
        }
    }
}
