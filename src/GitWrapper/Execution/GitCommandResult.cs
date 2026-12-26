using System;

namespace GitWrapper.Execution
{
    /// <summary>
    /// Captures the result of executing a Git CLI command.
    /// </summary>
    public sealed class GitCommandResult
    {
        public int ExitCode { get; }

        public string StandardOutput { get; }

        public string StandardError { get; }

        public TimeSpan Duration { get; }

        public bool IsSuccess => ExitCode == 0;

        public GitCommandResult(int exitCode, string standardOutput, string standardError, TimeSpan duration)
        {
            ExitCode = exitCode;
            StandardOutput = standardOutput ?? string.Empty;
            StandardError = standardError ?? string.Empty;
            Duration = duration;
        }
    }
}
