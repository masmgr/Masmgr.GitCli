using System;
using GitWrapper.Parsers;

namespace GitWrapper.Internal
{
    // GitCommandInvocation selects the C locale. Keep diagnostic text here and
    // let each operation decide which exit codes and repository states to accept.
    internal static class GitDiagnostics
    {
        // Discovery tolerates a missing ancestor only. A bad explicit Git directory
        // also says "not a git repository" and must still be reported to the caller.
        internal static bool IsDiscoveryMiss(string stderr) =>
            stderr.StartsWith("fatal: not a git repository (or any of the parent directories)", StringComparison.Ordinal) ||
            stderr.StartsWith("fatal: not a git repository (or any parent up to mount point ", StringComparison.Ordinal);

        internal static bool IsMissingHeadRef(string stderr) =>
            stderr.TrimEnd(ParserPrimitives.LineSeparators) == "fatal: 'HEAD' - not a valid ref";

        internal static bool IsAmbiguousHead(string stderr) =>
            stderr.TrimEnd(ParserPrimitives.LineSeparators) == "error: refname 'HEAD' is ambiguous";

        internal static bool IsUnbornBranch(string stderr)
        {
            var message = stderr.TrimEnd(ParserPrimitives.LineSeparators);
            return message.IndexOfAny(ParserPrimitives.LineSeparators) < 0 &&
                message.StartsWith("fatal: your current branch '", StringComparison.Ordinal) &&
                message.EndsWith("' does not have any commits yet", StringComparison.Ordinal);
        }

        internal static bool IsMissingObject(string stderr) =>
            stderr.StartsWith("fatal: invalid object name '", StringComparison.OrdinalIgnoreCase) ||
            stderr.StartsWith("fatal: Not a valid object name ", StringComparison.OrdinalIgnoreCase) ||
            (stderr.StartsWith("fatal: path '", StringComparison.Ordinal) &&
             (stderr.IndexOf(" does not exist in ", StringComparison.Ordinal) >= 0 ||
              stderr.IndexOf(" exists on disk, but not in ", StringComparison.Ordinal) >= 0));

        internal static bool IsNonBlob(string stderr) =>
            stderr.StartsWith("fatal: git cat-file ", StringComparison.Ordinal) &&
            stderr.TrimEnd(ParserPrimitives.LineSeparators).EndsWith(": bad file", StringComparison.Ordinal);

        internal static bool IsEmptyStash(string stdout) =>
            stdout.TrimEnd(ParserPrimitives.LineSeparators) == "No local changes to save";

        internal static bool IsRepositoryMissing(string output) =>
            ContainsOrdinalIgnoreCase(output, "not a git repository");

        internal static bool IsLockFailure(string output) =>
            ContainsOrdinalIgnoreCase(output, "index.lock") ||
            ContainsOrdinalIgnoreCase(output, "Unable to create") && ContainsOrdinalIgnoreCase(output, ".lock");

        internal static bool IsAuthenticationFailure(string output) =>
            ContainsOrdinalIgnoreCase(output, "Authentication failed") ||
            ContainsOrdinalIgnoreCase(output, "could not read Username") ||
            ContainsOrdinalIgnoreCase(output, "could not read Password") ||
            ContainsOrdinalIgnoreCase(output, "Permission denied (publickey") ||
            ContainsOrdinalIgnoreCase(output, "terminal prompts disabled");

        internal static bool IsNonFastForward(string output) =>
            ContainsOrdinalIgnoreCase(output, "non-fast-forward") ||
            ContainsOrdinalIgnoreCase(output, "Not possible to fast-forward") ||
            ContainsOrdinalIgnoreCase(output, "[rejected]") && ContainsOrdinalIgnoreCase(output, "fetch first");

        internal static bool IsEmptyCommit(string output) =>
            ContainsOrdinalIgnoreCase(output, "nothing to commit") ||
            ContainsOrdinalIgnoreCase(output, "no changes added to commit") ||
            ContainsOrdinalIgnoreCase(output, "nothing added to commit");

        internal static bool IsMergeConflict(string output) =>
            ContainsOrdinalIgnoreCase(output, "CONFLICT (") ||
            ContainsOrdinalIgnoreCase(output, "Automatic merge failed");

        private static bool ContainsOrdinalIgnoreCase(string source, string value) =>
            source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
