using System;
using GitWrapper.Credentials;
using GitWrapper.Execution;

namespace GitWrapper.Options
{
    /// <summary>
    /// Configuration options for creating a <see cref="GitRepository"/> instance.
    /// </summary>
    public sealed class GitRepositoryOptions
    {
        /// <summary>
        /// Optional explicit path to the git executable. If null, git is resolved from PATH.
        /// </summary>
        public string? GitExecutablePath { get; set; }

        /// <summary>
        /// Optional default command timeout.
        /// </summary>
        public TimeSpan? DefaultTimeout { get; set; }

        /// <summary>
        /// Optional default credentials applied to remote operations when per-call credentials are not provided.
        /// </summary>
        public GitCredentials? DefaultCredentials { get; set; }

        /// <summary>
        /// Optional custom command executor (primarily for unit testing or custom instrumentation).
        /// </summary>
        public IGitCommandExecutor? CommandExecutor { get; set; }

        /// <summary>
        /// Optional callback invoked after each Git CLI command completes with sanitized command, exit code, and duration.
        /// </summary>
        public Action<GitCommandTrace>? CommandTracer { get; set; }
    }
}
