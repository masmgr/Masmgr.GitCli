using System;

namespace Masmgr.GitCli.Execution
{
    /// <summary>
    /// Diagnostic trace record emitted after each Git CLI command completes.
    /// </summary>
    public sealed class GitCommandTrace
    {
        /// <summary>Gets the sanitized Git command line (embedded URL credentials are masked).</summary>
        public string Command { get; }

        /// <summary>Gets the working directory in which the command ran, if specified.</summary>
        public string? WorkingDirectory { get; }

        /// <summary>Gets the exit code returned by Git.</summary>
        public int ExitCode { get; }

        /// <summary>Gets the elapsed execution duration.</summary>
        public TimeSpan Duration { get; }

        /// <summary>Gets a value indicating whether the command succeeded (exit code 0).</summary>
        public bool IsSuccess => ExitCode == 0;

        /// <summary>Initializes a new instance of <see cref="GitCommandTrace"/>.</summary>
        public GitCommandTrace(
            string command,
            string? workingDirectory,
            int exitCode,
            TimeSpan duration)
        {
            Command = command ?? string.Empty;
            WorkingDirectory = workingDirectory;
            ExitCode = exitCode;
            Duration = duration;
        }
    }

    /// <summary>
    /// Progress update parsed from Git CLI <c>--progress</c> standard error output.
    /// </summary>
    public sealed class GitProgress
    {
        /// <summary>Gets the current phase label (for example, <c>Receiving objects</c>).</summary>
        public string Phase { get; }

        /// <summary>Gets the completion percentage (0-100), if present.</summary>
        public int? Percentage { get; }

        /// <summary>Gets the current item count, if present.</summary>
        public long? Current { get; }

        /// <summary>Gets the total item count, if present.</summary>
        public long? Total { get; }

        /// <summary>Gets the raw stderr line emitted by Git.</summary>
        public string RawLine { get; }

        /// <summary>Initializes a new instance of <see cref="GitProgress"/>.</summary>
        public GitProgress(
            string phase,
            int? percentage,
            long? current,
            long? total,
            string rawLine)
        {
            Phase = phase ?? string.Empty;
            Percentage = percentage;
            Current = current;
            Total = total;
            RawLine = rawLine ?? string.Empty;
        }
    }
}
