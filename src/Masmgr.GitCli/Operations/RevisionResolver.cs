using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    internal static class RevisionResolver
    {
        private static readonly string[] HeadTip = { "show-ref", "--verify", "--hash", "HEAD" };
        private static readonly string[] PeeledHeadTip = { "show-ref", "--verify", "--hash", "--dereference", "HEAD" };
        internal static readonly string[] SymbolicHead = { "symbolic-ref", "-q", "HEAD" };

        internal static async Task<ResolvedHead> ResolveSymbolicHeadAsync(GitRepositoryContext context, CancellationToken token)
        {
            var result = await context.QueryAsync(SymbolicHead, throwOnNonZeroExitCode: false, cancellationToken: token).ConfigureAwait(false);
            return ReadSymbolicHead(result);
        }

        internal static async Task<string?> GetCurrentBranchNameAsync(GitRepositoryContext context, CancellationToken token) =>
            (await ResolveSymbolicHeadAsync(context, token).ConfigureAwait(false)).LocalBranchName;

        internal static string? ReadBranchName(GitCommandResult result) => ReadSymbolicHead(result).LocalBranchName;

        private static ResolvedHead ReadSymbolicHead(GitCommandResult result)
        {
            if (result.IsQuietMiss)
            {
                return new ResolvedHead(null);
            }
            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, SymbolicHead);
            }

            var target = RepositoryInfoParser.ParseSymbolicHead(result.StandardOutput)
                ?? throw new InvalidDataException("Git returned an invalid symbolic HEAD.");
            return new ResolvedHead(target);
        }

        internal static async Task<ObjectId> RequireHeadTipAsync(GitRepositoryContext context, CancellationToken token) =>
            await ResolveHeadTipAsync(context, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Cannot create a branch or tag before the first commit.");

        // show-ref --verify reads the exact HEAD ref without Git's revision name fallback.
        internal static async Task<ObjectId?> ResolveHeadTipAsync(
            GitRepositoryContext context, CancellationToken token, bool dereference = false)
        {
            var args = dereference ? PeeledHeadTip : HeadTip;
            var result = await context.QueryAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return dereference
                    ? RepositoryInfoParser.ParseDereferencedHead(result.StandardOutput)
                    : ParserPrimitives.ParseObjectId(result.StandardOutput);
            }

            var missing = result.IsQuietMiss ||
                (result.ExitCode == GitException.FatalExitCode && result.StandardOutput.Length == 0 &&
                    GitDiagnostics.IsMissingHeadRef(result.StandardError));
            if (missing && await IsUnbornHeadAsync(context, token).ConfigureAwait(false))
            {
                return null;
            }
            throw GitRepositoryContext.CreateClassifiedException(result, args);
        }

        internal static async Task<ObjectId?> ResolveCommitAsync(
            GitRepositoryContext context, string revision, CancellationToken token)
        {
            var args = new[] { "rev-parse", "--verify", "--quiet", revision + "^{commit}" };
            var result = await context.QueryAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return ParserPrimitives.ParseObjectId(result.StandardOutput);
            }

            // Even with --verify, Git can emit a complete range expansion before rejecting it.
            if (result.ExitedOneWithoutStderr && RevisionRangeParser.IsExpansion(revision, result.StandardOutput))
            {
                return null;
            }

            if (result.IsQuietMiss && (revision != "HEAD" || await IsUnbornHeadAsync(context, token).ConfigureAwait(false)))
            {
                return null;
            }
            throw GitRepositoryContext.CreateClassifiedException(result, args);
        }

        private static async Task<bool> IsUnbornHeadAsync(GitRepositoryContext context, CancellationToken token)
        {
            var head = await ResolveHeadStateAsync(context, null, token).ConfigureAwait(false);
            return head.State == HeadState.Unborn;
        }

        // A ref named HEAD can itself be symbolic. A name from rev-parse is conclusive
        // only when it matches the target of the repository's own symbolic HEAD.
        internal static async Task<ResolvedHead> ResolveHeadStateAsync(
            GitRepositoryContext context, string? resolvedReference, CancellationToken token)
        {
            var head = await ResolveSymbolicHeadAsync(context, token).ConfigureAwait(false);
            var target = head.LocalBranchReference;
            if (target == null || target == resolvedReference)
            {
                return head;
            }

            // A missing local branch is unborn. A broken ref or missing object is an error.
            var args = new[] { "show-ref", "--verify", "--quiet", target };
            var reference = await context.QueryAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            if (reference.IsQuietMiss)
            {
                return new ResolvedHead(target, unborn: true);
            }
            if (!reference.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(reference, args);
            }
            return head;
        }
    }
}
