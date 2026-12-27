using System;

namespace Masmgr.GitCli.Execution
{
    /// <summary>
    /// Captures the raw binary standard output of executing a Git CLI command (for example, <c>git cat-file</c>).
    /// </summary>
    public sealed class GitBinaryCommandResult
    {
        /// <summary>Gets the process exit code.</summary>
        public int ExitCode { get; }

        /// <summary>Gets the raw standard output bytes without encoding conversion.</summary>
        public byte[] StandardOutput { get; }

        /// <summary>Gets the standard error text decoded as UTF-8.</summary>
        public string StandardError { get; }

        /// <summary>Gets the elapsed execution time of the command.</summary>
        public TimeSpan Duration { get; }

        /// <summary>Gets a value indicating whether the command exited with code 0.</summary>
        public bool IsSuccess => ExitCode == 0;

        /// <summary>Initializes a new instance of <see cref="GitBinaryCommandResult"/>.</summary>
        /// <param name="exitCode">The process exit code.</param>
        /// <param name="standardOutput">The raw standard output bytes.</param>
        /// <param name="standardError">The standard error text.</param>
        /// <param name="duration">The command execution duration.</param>
        public GitBinaryCommandResult(int exitCode, byte[] standardOutput, string standardError, TimeSpan duration)
        {
            ExitCode = exitCode;
            StandardOutput = standardOutput ?? Array.Empty<byte>();
            StandardError = standardError ?? string.Empty;
            Duration = duration;
        }
    }
}
