using System;

namespace Masmgr.GitCli.Operations
{
    internal enum HeadState
    {
        Attached,
        Detached,
        NonLocal,
        Unborn
    }

    // Only a symbolic HEAD under refs/heads/ can name a local (possibly unborn) branch.
    internal sealed class ResolvedHead
    {
        private const string LocalBranchPrefix = "refs/heads/";

        internal HeadState State { get; }
        internal string? SymbolicTarget { get; }
        internal string? LocalBranchName { get; }
        internal string? LocalBranchReference => LocalBranchName == null ? null : SymbolicTarget;

        internal ResolvedHead(string? symbolicTarget, bool unborn = false)
        {
            SymbolicTarget = symbolicTarget;
            if (symbolicTarget == null)
            {
                State = HeadState.Detached;
            }
            else if (symbolicTarget.StartsWith(LocalBranchPrefix, StringComparison.Ordinal))
            {
                LocalBranchName = symbolicTarget.Substring(LocalBranchPrefix.Length);
                State = unborn ? HeadState.Unborn : HeadState.Attached;
            }
            else
            {
                State = HeadState.NonLocal;
            }
        }
    }
}
