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

            if (ContainsOrdinalIgnoreCase(combined, "not a git repository"))
            {
                return new RepositoryNotFoundException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (ContainsOrdinalIgnoreCase(combined, "index.lock") ||
                ContainsOrdinalIgnoreCase(combined, "Unable to create") && ContainsOrdinalIgnoreCase(combined, ".lock"))
            {
                return new LockedFileException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (ContainsOrdinalIgnoreCase(combined, "Authentication failed") ||
                ContainsOrdinalIgnoreCase(combined, "could not read Username") ||
                ContainsOrdinalIgnoreCase(combined, "could not read Password") ||
                ContainsOrdinalIgnoreCase(combined, "Permission denied (publickey") ||
                ContainsOrdinalIgnoreCase(combined, "terminal prompts disabled"))
            {
                return new GitAuthenticationException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (ContainsOrdinalIgnoreCase(combined, "non-fast-forward") ||
                ContainsOrdinalIgnoreCase(combined, "Not possible to fast-forward") ||
                ContainsOrdinalIgnoreCase(combined, "[rejected]") && ContainsOrdinalIgnoreCase(combined, "fetch first"))
            {
                return new NonFastForwardException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (ContainsOrdinalIgnoreCase(combined, "nothing to commit") ||
                ContainsOrdinalIgnoreCase(combined, "no changes added to commit") ||
                ContainsOrdinalIgnoreCase(combined, "nothing added to commit"))
            {
                return new EmptyCommitException(summary, exitCode, standardOutput, standardError, commandDisplay);
            }

            if (ContainsOrdinalIgnoreCase(combined, "CONFLICT (") ||
                ContainsOrdinalIgnoreCase(combined, "Automatic merge failed"))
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

        private static bool ContainsOrdinalIgnoreCase(string source, string value)
        {
            return source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
