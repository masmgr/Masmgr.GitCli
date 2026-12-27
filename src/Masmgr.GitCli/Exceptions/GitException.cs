using System;
using System.Collections.Generic;

namespace Masmgr.GitCli.Exceptions
{
    /// <summary>
    /// Base exception thrown when a Git CLI command fails.
    /// </summary>
    public class GitException : Exception
    {
        internal const int FatalExitCode = 128;

        /// <summary>Gets the process exit code returned by Git.</summary>
        public int ExitCode { get; }

        /// <summary>Gets the sanitized standard output captured from Git.</summary>
        public string StandardOutput { get; }

        /// <summary>Gets the sanitized standard error captured from Git.</summary>
        public string StandardError { get; }

        /// <summary>Gets the sanitized Git command line that failed, if available.</summary>
        public string? Command { get; }

        /// <summary>
        /// Initializes a new instance of <see cref="GitException"/>.
        /// </summary>
        /// <param name="message">The error message describing the failure.</param>
        /// <param name="exitCode">The exit code returned by the Git process.</param>
        /// <param name="standardOutput">The captured standard output.</param>
        /// <param name="standardError">The captured standard error.</param>
        /// <param name="command">The sanitized command representation.</param>
        /// <param name="innerException">An optional inner exception.</param>
        public GitException(
            string message,
            int exitCode = -1,
            string? standardOutput = null,
            string? standardError = null,
            string? command = null,
            Exception? innerException = null)
            : base(message, innerException)
        {
            ExitCode = exitCode;
            StandardOutput = standardOutput ?? string.Empty;
            StandardError = standardError ?? string.Empty;
            Command = command;
        }
    }

    /// <summary>
    /// Thrown when the <c>git</c> executable cannot be located or started.
    /// </summary>
    public sealed class GitNotFoundException : GitException
    {
        /// <summary>Initializes a new instance of <see cref="GitNotFoundException"/>.</summary>
        /// <param name="message">The error message.</param>
        /// <param name="innerException">An optional inner exception.</param>
        public GitNotFoundException(string message, Exception? innerException = null)
            : base(message, -1, null, null, null, innerException)
        {
        }
    }

    /// <summary>
    /// Thrown when the target directory is not a valid Git repository.
    /// </summary>
    public sealed class RepositoryNotFoundException : GitException
    {
        /// <summary>Initializes a new instance of <see cref="RepositoryNotFoundException"/>.</summary>
        /// <param name="message">The error message.</param>
        /// <param name="exitCode">The exit code returned by Git.</param>
        /// <param name="standardOutput">The captured standard output.</param>
        /// <param name="standardError">The captured standard error.</param>
        /// <param name="command">The sanitized command representation.</param>
        public RepositoryNotFoundException(
            string message,
            int exitCode = FatalExitCode,
            string? standardOutput = null,
            string? standardError = null,
            string? command = null)
            : base(message, exitCode, standardOutput, standardError, command)
        {
        }
    }

    /// <summary>
    /// Thrown when a merge, pull, or stash operation results in unresolved conflicts.
    /// </summary>
    public sealed class MergeConflictException : GitException
    {
        /// <summary>Gets the list of file paths with merge conflicts.</summary>
        public IReadOnlyList<string> ConflictedFiles { get; }

        /// <summary>Initializes a new instance of <see cref="MergeConflictException"/>.</summary>
        /// <param name="message">The error message.</param>
        /// <param name="conflictedFiles">The conflicted file paths, if known.</param>
        /// <param name="exitCode">The exit code returned by Git.</param>
        /// <param name="standardOutput">The captured standard output.</param>
        /// <param name="standardError">The captured standard error.</param>
        /// <param name="command">The sanitized command representation.</param>
        public MergeConflictException(
            string message,
            IReadOnlyList<string>? conflictedFiles = null,
            int exitCode = 1,
            string? standardOutput = null,
            string? standardError = null,
            string? command = null)
            : base(message, exitCode, standardOutput, standardError, command)
        {
            ConflictedFiles = conflictedFiles ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// Thrown when attempting to create a commit with nothing staged and <c>AllowEmptyCommit</c> is <see langword="false"/>.
    /// </summary>
    public sealed class EmptyCommitException : GitException
    {
        /// <summary>Initializes a new instance of <see cref="EmptyCommitException"/>.</summary>
        /// <param name="message">The error message.</param>
        /// <param name="exitCode">The exit code returned by Git.</param>
        /// <param name="standardOutput">The captured standard output.</param>
        /// <param name="standardError">The captured standard error.</param>
        /// <param name="command">The sanitized command representation.</param>
        public EmptyCommitException(
            string message,
            int exitCode = 1,
            string? standardOutput = null,
            string? standardError = null,
            string? command = null)
            : base(message, exitCode, standardOutput, standardError, command)
        {
        }
    }

    /// <summary>
    /// Thrown when a push or fast-forward-only merge fails because it is not a fast-forward.
    /// </summary>
    public sealed class NonFastForwardException : GitException
    {
        /// <summary>Initializes a new instance of <see cref="NonFastForwardException"/>.</summary>
        /// <param name="message">The error message.</param>
        /// <param name="exitCode">The exit code returned by Git.</param>
        /// <param name="standardOutput">The captured standard output.</param>
        /// <param name="standardError">The captured standard error.</param>
        /// <param name="command">The sanitized command representation.</param>
        public NonFastForwardException(
            string message,
            int exitCode = 1,
            string? standardOutput = null,
            string? standardError = null,
            string? command = null)
            : base(message, exitCode, standardOutput, standardError, command)
        {
        }
    }

    /// <summary>
    /// Thrown when remote authentication fails.
    /// </summary>
    public sealed class GitAuthenticationException : GitException
    {
        /// <summary>Initializes a new instance of <see cref="GitAuthenticationException"/>.</summary>
        /// <param name="message">The error message.</param>
        /// <param name="exitCode">The exit code returned by Git.</param>
        /// <param name="standardOutput">The captured standard output.</param>
        /// <param name="standardError">The captured standard error.</param>
        /// <param name="command">The sanitized command representation.</param>
        public GitAuthenticationException(
            string message,
            int exitCode = FatalExitCode,
            string? standardOutput = null,
            string? standardError = null,
            string? command = null)
            : base(message, exitCode, standardOutput, standardError, command)
        {
        }
    }

    /// <summary>
    /// Thrown when a Git lock file (such as <c>.git/index.lock</c>) prevents the operation.
    /// </summary>
    public sealed class LockedFileException : GitException
    {
        /// <summary>Initializes a new instance of <see cref="LockedFileException"/>.</summary>
        /// <param name="message">The error message.</param>
        /// <param name="exitCode">The exit code returned by Git.</param>
        /// <param name="standardOutput">The captured standard output.</param>
        /// <param name="standardError">The captured standard error.</param>
        /// <param name="command">The sanitized command representation.</param>
        public LockedFileException(
            string message,
            int exitCode = FatalExitCode,
            string? standardOutput = null,
            string? standardError = null,
            string? command = null)
            : base(message, exitCode, standardOutput, standardError, command)
        {
        }
    }
}
