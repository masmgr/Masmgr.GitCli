using System;
using System.Collections.Generic;
using GitWrapper.Credentials;

namespace GitWrapper.Execution
{
    /// <summary>
    /// Describes a single Git CLI command invocation.
    /// </summary>
    public sealed class GitCommandRequest
    {
        public IReadOnlyList<string> Arguments { get; }

        public string? WorkingDirectory { get; }

        public string? StandardInput { get; }

        public IReadOnlyDictionary<string, string?>? EnvironmentVariables { get; }

        public GitCredentials? Credentials { get; }

        /// <summary>
        /// When true, non-zero exit codes throw a classified <see cref="Exceptions.GitException"/>.
        /// </summary>
        public bool ThrowOnNonZeroExitCode { get; }

        public TimeSpan? Timeout { get; }

        public GitCommandRequest(
            IReadOnlyList<string> arguments,
            string? workingDirectory = null,
            string? standardInput = null,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            TimeSpan? timeout = null)
        {
            Arguments = arguments ?? throw new ArgumentNullException(nameof(arguments));
            WorkingDirectory = workingDirectory;
            StandardInput = standardInput;
            EnvironmentVariables = environmentVariables;
            Credentials = credentials;
            ThrowOnNonZeroExitCode = throwOnNonZeroExitCode;
            Timeout = timeout;
        }
    }
}
