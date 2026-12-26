using System;
using System.Collections.Generic;

namespace GitWrapper.Exceptions
{
    /// <summary>
    /// Base exception thrown when a Git CLI command fails.
    /// </summary>
    public class GitException : Exception
    {
        public int ExitCode { get; }

        public string StandardOutput { get; }

        public string StandardError { get; }

        public string? Command { get; }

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
    /// Thrown when the git executable cannot be located or executed.
    /// </summary>
    public sealed class GitNotFoundException : GitException
    {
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
        public RepositoryNotFoundException(
            string message,
            int exitCode = 128,
            string? standardOutput = null,
            string? standardError = null,
            string? command = null)
            : base(message, exitCode, standardOutput, standardError, command)
        {
        }
    }

    /// <summary>
    /// Thrown when a merge, pull, or stash operation results in conflicts.
    /// </summary>
    public sealed class MergeConflictException : GitException
    {
        public IReadOnlyList<string> ConflictedFiles { get; }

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
    /// Thrown when attempting to create a commit with nothing staged and AllowEmpty is false.
    /// </summary>
    public sealed class EmptyCommitException : GitException
    {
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
    /// Thrown when a push or merge fails because it is not a fast-forward.
    /// </summary>
    public sealed class NonFastForwardException : GitException
    {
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
        public GitAuthenticationException(
            string message,
            int exitCode = 128,
            string? standardOutput = null,
            string? standardError = null,
            string? command = null)
            : base(message, exitCode, standardOutput, standardError, command)
        {
        }
    }

    /// <summary>
    /// Thrown when a Git lock file (e.g. .git/index.lock) prevents the operation.
    /// </summary>
    public sealed class LockedFileException : GitException
    {
        public LockedFileException(
            string message,
            int exitCode = 128,
            string? standardOutput = null,
            string? standardError = null,
            string? command = null)
            : base(message, exitCode, standardOutput, standardError, command)
        {
        }
    }
}
