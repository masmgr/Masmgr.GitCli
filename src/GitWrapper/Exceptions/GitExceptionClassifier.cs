using System;
using System.Collections.Generic;
using GitWrapper.Execution;

namespace GitWrapper.Exceptions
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

            if (IsRepositoryMissing(combined))
            {
                return new RepositoryNotFoundException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (IsLockFailure(combined))
            {
                return new LockedFileException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (IsAuthenticationFailure(combined))
            {
                return new GitAuthenticationException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (IsNonFastForward(combined))
            {
                return new NonFastForwardException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (IsEmptyCommit(combined))
            {
                return new EmptyCommitException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (IsMergeConflict(combined))
            {
                return new MergeConflictException(summary, null, exitCode, standardOutput, standardError, commandDisplay);
            }

            return new GitException(summary, exitCode, standardOutput, standardError, commandDisplay);
        }

        private static bool IsRepositoryMissing(string output) =>
            ContainsOrdinalIgnoreCase(output, "not a git repository");

        private static bool IsLockFailure(string output) =>
            ContainsOrdinalIgnoreCase(output, "index.lock") ||
            ContainsOrdinalIgnoreCase(output, "Unable to create") && ContainsOrdinalIgnoreCase(output, ".lock");

        private static bool IsAuthenticationFailure(string output) =>
            ContainsOrdinalIgnoreCase(output, "Authentication failed") ||
            ContainsOrdinalIgnoreCase(output, "could not read Username") ||
            ContainsOrdinalIgnoreCase(output, "could not read Password") ||
            ContainsOrdinalIgnoreCase(output, "Permission denied (publickey") ||
            ContainsOrdinalIgnoreCase(output, "terminal prompts disabled");

        private static bool IsNonFastForward(string output) =>
            ContainsOrdinalIgnoreCase(output, "non-fast-forward") ||
            ContainsOrdinalIgnoreCase(output, "Not possible to fast-forward") ||
            ContainsOrdinalIgnoreCase(output, "[rejected]") && ContainsOrdinalIgnoreCase(output, "fetch first");

        private static bool IsEmptyCommit(string output) =>
            ContainsOrdinalIgnoreCase(output, "nothing to commit") ||
            ContainsOrdinalIgnoreCase(output, "no changes added to commit") ||
            ContainsOrdinalIgnoreCase(output, "nothing added to commit");

        private static bool IsMergeConflict(string output) =>
            ContainsOrdinalIgnoreCase(output, "CONFLICT (") ||
            ContainsOrdinalIgnoreCase(output, "Automatic merge failed");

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

        private static bool ContainsOrdinalIgnoreCase(string source, string value)
        {
            return source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
