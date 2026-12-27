using System;

namespace Masmgr.GitCli.Execution
{
    /// <summary>
    /// Captures the text result of executing a Git CLI command.
    /// </summary>
    public sealed class GitCommandResult
    {
        /// <summary>Gets the process exit code.</summary>
        public int ExitCode { get; }

        /// <summary>Gets the standard output decoded as UTF-8.</summary>
        public string StandardOutput { get; }

        /// <summary>Gets the standard error decoded as UTF-8.</summary>
        public string StandardError { get; }

        /// <summary>Gets the elapsed execution time of the command.</summary>
        public TimeSpan Duration { get; }

        /// <summary>Gets a value indicating whether the command exited with code 0.</summary>
        public bool IsSuccess => ExitCode == 0;

        // Callers accepting stdout on exit 1 must validate that command's output format.
        internal bool ExitedOneWithoutStderr => ExitCode == 1 && StandardError.Length == 0;

        internal bool IsQuietMiss => ExitedOneWithoutStderr && StandardOutput.Length == 0;

        /// <summary>Initializes a new instance of <see cref="GitCommandResult"/>.</summary>
        /// <param name="exitCode">The process exit code.</param>
        /// <param name="standardOutput">The captured standard output text.</param>
        /// <param name="standardError">The captured standard error text.</param>
        /// <param name="duration">The command execution duration.</param>
        public GitCommandResult(int exitCode, string standardOutput, string standardError, TimeSpan duration)
        {
            ExitCode = exitCode;
            StandardOutput = standardOutput ?? string.Empty;
            StandardError = standardError ?? string.Empty;
            Duration = duration;
        }
    }
}
