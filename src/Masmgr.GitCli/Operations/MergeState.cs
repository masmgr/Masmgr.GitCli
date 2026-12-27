using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Operations
{
    // State observed under the write lease immediately before Git changes the repository.
    internal sealed class MergeState(MergeOperation operation, ObjectId? head, ObjectId? target, bool hadConflicts)
    {
        internal MergeOperation Operation { get; } = operation;
        internal ObjectId? Head { get; } = head;
        internal ObjectId? Target { get; } = target;
        internal bool HadConflicts { get; } = hadConflicts;

        // Git configuration can enable autostash without an explicit command flag.
        internal bool CanAutoStash => Operation is MergeOperation.Merge or MergeOperation.Squash
            or MergeOperation.Pull or MergeOperation.PullWithRebase or MergeOperation.Rebase;
    }
}
