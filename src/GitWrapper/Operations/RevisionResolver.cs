using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal static class RevisionResolver
    {
        internal static readonly string[] SymbolicHead = { "symbolic-ref", "-q", "HEAD" };

        internal static async Task<string?> GetCurrentBranchNameAsync(GitRepositoryContext context, CancellationToken token)
        {
            var result = await context.QueryAsync(SymbolicHead, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            return ReadBranchName(result);
        }

        internal static string? ReadBranchName(GitCommandResult result)
        {
            if (result.IsQuietMiss)
            {
                return null;
            }

            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, SymbolicHead);
            }

            const string prefix = "refs/heads/";
            var name = result.StandardOutput.TrimEnd(ParserPrimitives.LineSeparators);
            return name.StartsWith(prefix, StringComparison.Ordinal) ? name.Substring(prefix.Length) : null;
        }

        internal static async Task<ObjectId?> ResolveCommitAsync(
            GitRepositoryContext context, string revision, CancellationToken token)
        {
            var args = new[] { "rev-parse", "--verify", "--quiet", revision + "^{commit}" };
            var result = await context.QueryAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return ObjectId.TryParse(result.StandardOutput, out var id)
                    ? id
                    : throw new InvalidDataException("Git returned an invalid commit ID.");
            }

            if (result.IsQuietMiss && (revision != "HEAD" || await IsUnbornHeadAsync(context, token).ConfigureAwait(false)))
            {
                return null;
            }
            throw GitRepositoryContext.CreateClassifiedException(result, args);
        }

        // A quiet rev-parse miss can also mean a broken ref or a missing commit object.
        // Only a symbolic HEAD pointing to an absent local branch is unborn.
        internal static async Task<bool> IsUnbornHeadAsync(GitRepositoryContext context, CancellationToken token)
        {
            var symbolic = await context.QueryAsync(SymbolicHead, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            if (!symbolic.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(symbolic, SymbolicHead);
            }

            var branch = symbolic.StandardOutput.TrimEnd(ParserPrimitives.LineSeparators);
            if (!branch.StartsWith("refs/heads/", StringComparison.Ordinal))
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
