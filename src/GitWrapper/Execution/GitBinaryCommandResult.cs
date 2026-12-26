using System;

namespace GitWrapper.Execution
{
    /// <summary>
    /// Captures the raw binary standard output of executing a Git CLI command (e.g. git cat-file).
    /// </summary>
    public sealed class GitBinaryCommandResult
    {
        public int ExitCode { get; }

        public byte[] StandardOutput { get; }

        public string StandardError { get; }

        public TimeSpan Duration { get; }

        public bool IsSuccess => ExitCode == 0;

        public GitBinaryCommandResult(int exitCode, byte[] standardOutput, string standardError, TimeSpan duration)
        {
            ExitCode = exitCode;
            StandardOutput = standardOutput ?? Array.Empty<byte>();
            StandardError = standardError ?? string.Empty;
            Duration = duration;
        }
    }
}
