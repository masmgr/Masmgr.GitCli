using System.Collections.Generic;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;

namespace Masmgr.GitCli.Exceptions
{
    /// <summary>
    /// Classifies Git CLI failure outputs into specific <see cref="GitException"/> subclasses.
    /// </summary>
    public static class GitExceptionClassifier
    {
        internal static GitException ClassifyCommand(
            int exitCode, string standardOutput, string standardError, IReadOnlyList<string> arguments) =>
            Classify(
                exitCode,
                GitCommandSanitizer.SanitizeText(standardOutput),
                GitCommandSanitizer.SanitizeText(standardError),
                GitCommandSanitizer.FormatCommandForDisplay(arguments));

        /// <summary>
        /// Classifies a failed Git CLI invocation into the most specific <see cref="GitException"/> subclass.
        /// </summary>
        /// <param name="exitCode">The non-zero exit code returned by Git.</param>
        /// <param name="standardOutput">The captured standard output.</param>
        /// <param name="standardError">The captured standard error.</param>
        /// <param name="commandDisplay">The sanitized command string for diagnostics.</param>
        /// <returns>A classified <see cref="GitException"/> instance.</returns>
        public static GitException Classify(
            int exitCode,
            string standardOutput,
            string standardError,
            string? commandDisplay)
        {
            var combined = string.IsNullOrWhiteSpace(standardError)
                ? standardOutput
                : standardError + "\n" + standardOutput;

            var summary = BuildSummaryMessage(exitCode, standardError, standardOutput, commandDisplay);

            if (GitDiagnostics.IsRepositoryMissing(combined))
            {
                return new RepositoryNotFoundException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (GitDiagnostics.IsLockFailure(combined))
            {
                return new LockedFileException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (GitDiagnostics.IsAuthenticationFailure(combined))
            {
                return new GitAuthenticationException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (GitDiagnostics.IsNonFastForward(combined))
            {
                return new NonFastForwardException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (GitDiagnostics.IsEmptyCommit(combined))
            {
                return new EmptyCommitException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (GitDiagnostics.IsMergeConflict(combined))
            {
                return new MergeConflictException(summary, null, exitCode, standardOutput, standardError, commandDisplay);
            }

            return new GitException(summary, exitCode, standardOutput, standardError, commandDisplay);
        }

        private static string BuildSummaryMessage(
            int exitCode,
            string standardError,
            string standardOutput,
            string? commandDisplay)
        {
            var detail = !string.IsNullOrWhiteSpace(standardError)
                ? standardError.Trim()
                : standardOutput.Trim();

            if (string.IsNullOrEmpty(detail))
            {
                return string.IsNullOrEmpty(commandDisplay)
                    ? $"Git command failed with exit code {exitCode}."
                    : $"Git command '{commandDisplay}' failed with exit code {exitCode}.";
            }

            return string.IsNullOrEmpty(commandDisplay)
                ? $"Git command failed (exit code {exitCode}): {detail}"
                : $"Git command '{commandDisplay}' failed (exit code {exitCode}): {detail}";
        }
    }
}
