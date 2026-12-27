using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal enum HeadState
    {
        Attached,
        Detached,
        Unborn
    }

    internal static class RevisionResolver
    {
        private const string LocalBranchPrefix = "refs/heads/";
        private static readonly string[] HeadTip = { "show-ref", "--verify", "--hash", "HEAD" };
        internal static readonly string[] SymbolicHead = { "symbolic-ref", "-q", "HEAD" };

        private static Task<GitCommandResult> QuerySymbolicHeadAsync(GitRepositoryContext context, CancellationToken token) =>
            context.QueryAsync(SymbolicHead, throwOnNonZeroExitCode: false, cancellationToken: token);

        internal static async Task<string?> GetCurrentBranchNameAsync(GitRepositoryContext context, CancellationToken token) =>
            ReadBranchName(await QuerySymbolicHeadAsync(context, token).ConfigureAwait(false));

        internal static string? ReadBranchName(GitCommandResult result)
        {
            var target = ReadSymbolicHead(result);
            return target != null && target.StartsWith(LocalBranchPrefix, StringComparison.Ordinal)
                ? target.Substring(LocalBranchPrefix.Length) : null;
        }

        internal static async Task<bool> IsHeadDetachedAsync(GitRepositoryContext context, CancellationToken token)
        {
            var result = await QuerySymbolicHeadAsync(context, token).ConfigureAwait(false);
            return ReadSymbolicHead(result) == null;
        }

        // A successful metadata query omits the name only for an ambiguous HEAD.
        internal static async Task<HeadState> ResolveHeadStateAsync(GitRepositoryContext context, string? reference, CancellationToken token)
        {
            if (reference == null)
            {
                return await IsHeadDetachedAsync(context, token).ConfigureAwait(false)
                    ? HeadState.Detached : HeadState.Attached;
            }
            if (reference == "HEAD")
            {
                return HeadState.Detached;
            }

            // Before the first commit Git may resolve HEAD to a tag of the same name.
            if (!reference.StartsWith(LocalBranchPrefix, StringComparison.Ordinal) &&
                await IsUnbornHeadAsync(context, token).ConfigureAwait(false))
            {
                return HeadState.Unborn;
            }
            return HeadState.Attached;
        }

        private static string? ReadSymbolicHead(GitCommandResult result)
        {
            if (result.IsQuietMiss && result.StandardOutput.Length == 0)
            {
                return null;
            }
            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, SymbolicHead);
            }

            return RepositoryInfoParser.ParseSymbolicHead(result.StandardOutput)
                ?? throw new InvalidDataException("Git returned an invalid symbolic HEAD.");
        }

        // show-ref --verify reads the exact HEAD ref without Git's revision name fallback.
        internal static async Task<ObjectId?> ResolveHeadTipAsync(GitRepositoryContext context, CancellationToken token)
        {
            var result = await context.QueryAsync(HeadTip, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return ParseId(result.StandardOutput);
            }

            var missing = result.IsQuietMiss ||
                (result.ExitCode == GitException.FatalExitCode && GitDiagnostics.IsMissingHeadRef(result.StandardError));
            if (missing && result.StandardOutput.Length == 0 && await IsUnbornHeadAsync(context, token).ConfigureAwait(false))
            {
                return null;
            }
            throw GitRepositoryContext.CreateClassifiedException(result, HeadTip);
        }

        internal static async Task<ObjectId?> ResolveCommitAsync(
            GitRepositoryContext context, string revision, CancellationToken token)
        {
            var args = new[] { "rev-parse", "--verify", "--quiet", revision + "^{commit}" };
            var result = await context.QueryAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return ParseId(result.StandardOutput);
            }

            if (result.IsQuietMiss && (revision != "HEAD" || await IsUnbornHeadAsync(context, token).ConfigureAwait(false)))
            {
                return null;
            }
            throw GitRepositoryContext.CreateClassifiedException(result, args);
        }

        private static ObjectId ParseId(string output) =>
            ObjectId.TryParse(output, out var id) ? id! : throw new InvalidDataException("Git returned an invalid object ID.");

        // A quiet rev-parse miss can also mean a broken ref or a missing commit object.
        // Only a symbolic HEAD pointing to an absent local branch is unborn.
        internal static async Task<bool> IsUnbornHeadAsync(GitRepositoryContext context, CancellationToken token)
        {
            var symbolic = await QuerySymbolicHeadAsync(context, token).ConfigureAwait(false);
            var branch = ReadSymbolicHead(symbolic);
            if (branch == null || !branch.StartsWith(LocalBranchPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            var args = new[] { "show-ref", "--verify", "--quiet", branch };
            var reference = await context.QueryAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            if (!reference.IsSuccess && !reference.IsQuietMiss)
            {
                throw GitRepositoryContext.CreateClassifiedException(reference, args);
            }
            return reference.IsQuietMiss;
        }
    }
}
