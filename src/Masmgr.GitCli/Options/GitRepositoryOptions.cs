using System;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Options
{
    /// <summary>
    /// Configuration options for creating a <see cref="GitRepository"/> instance.
    /// Each open, init or clone captures these settings before its first Git command.
    /// Subsequent changes apply only to new operations that accept these options.
    /// </summary>
    public sealed class GitRepositoryOptions
    {
        internal const int DefaultMaxConcurrentReads = 4;

        /// <summary>
        /// Maximum simultaneous read commands per repository. Defaults to four.
        /// Use the same positive limit for workers sharing a repository.
        /// </summary>
        public int MaxConcurrentReads { get; set; } = DefaultMaxConcurrentReads;

        /// <summary>Maximum raw bytes per blob buffered by file, text, batch or blob enumeration APIs.
        /// Null allows any size. Streaming copies and callbacks bypass this limit.</summary>
        public long? MaxBlobSizeBytes { get; set; }

        /// <summary>Maximum total payload bytes returned by a file or blob batch dictionary.
        /// Null allows any total. Distinct file paths count separately even for identical blobs.</summary>
        public long? MaxBatchSizeBytes { get; set; }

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
