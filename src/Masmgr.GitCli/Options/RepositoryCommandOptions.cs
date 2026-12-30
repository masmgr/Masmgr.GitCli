using System;
using System.Collections.Generic;
using System.Text;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Options
{
    /// <summary>Options for <c>git init</c>.</summary>
    public sealed class InitOptions
    {
        /// <summary>Gets or sets a value indicating whether to create a bare repository (<c>--bare</c>).</summary>
        public bool IsBare { get; set; }

        /// <summary>Gets or sets an optional initial branch name (<c>--initial-branch</c>, Git 2.28 or later).</summary>
        public string? InitialBranchName { get; set; }
    }

    /// <summary>Options for <c>git clone</c>.</summary>
    public sealed class CloneOptions
    {
        /// <summary>Gets or sets an optional branch or tag to check out (<c>--branch</c>).</summary>
        public string? BranchName { get; set; }

        /// <summary>Gets or sets a value indicating whether to create a bare clone (<c>--bare</c>).</summary>
        public bool IsBare { get; set; }

        /// <summary>Gets or sets a value indicating whether to clone submodules recursively (<c>--recurse-submodules</c>).</summary>
        public bool RecurseSubmodules { get; set; }

        /// <summary>Gets or sets an optional shallow clone depth (<c>--depth</c>).</summary>
        public int? Depth { get; set; }

        /// <summary>Gets or sets a value indicating whether to clone only a single branch (<c>--single-branch</c>).</summary>
        public bool SingleBranch { get; set; }

        /// <summary>Gets or sets optional credentials for cloning from authenticated remotes.</summary>
        public GitCredentials? Credentials { get; set; }

        /// <summary>Gets or sets an optional progress sink receiving parsed <c>--progress</c> updates.</summary>
        public IProgress<GitProgress>? Progress { get; set; }
    }

    /// <summary>Options for <c>git status</c>.</summary>
    public sealed class StatusOptions
    {
        /// <summary>Gets or sets whether to include ignored files. Defaults to true for LibGit2Sharp compatibility.</summary>
        public bool IncludeIgnored { get; set; } = true;

        /// <summary>Gets or sets a value indicating whether to include untracked files. Defaults to <see langword="true"/>.</summary>
        public bool IncludeUntracked { get; set; } = true;

        /// <summary>Gets or sets a nonempty list of pathspecs for status inspection, or null for all paths.</summary>
        public IReadOnlyList<string>? PathSpec { get; set; }
    }

    /// <summary>Options for staging files via <c>git add</c>.</summary>
    public sealed class StageOptions
    {
        /// <summary>Gets or sets a value indicating whether to force-stage ignored files (<c>--force</c>).</summary>
        public bool IncludeIgnored { get; set; }

        /// <summary>Gets or sets a value indicating whether to stage only already-tracked files (<c>--update</c>).</summary>
        public bool UpdateOnly { get; set; }
    }

    /// <summary>Options for <c>git commit</c>.</summary>
    public sealed class CommitOptions
    {
        /// <summary>Gets or sets a value indicating whether to allow creating an empty commit (<c>--allow-empty</c>).</summary>
        public bool AllowEmptyCommit { get; set; }

        /// <summary>Gets or sets a value indicating whether to amend the previous commit (<c>--amend</c>).</summary>
        public bool AmendPreviousCommit { get; set; }

        /// <summary>Gets or sets a value indicating whether Git should normalize the commit message. When <see langword="false"/>, passes <c>--cleanup=verbatim</c>.</summary>
        public bool PrettifyMessage { get; set; } = true;
    }

    /// <summary>Options for querying commit history via <c>git log</c>.</summary>
    public sealed class LogOptions
    {
        /// <summary>Gets or sets the starting revision to include commits reachable from.</summary>
        public string? IncludeReachableFrom { get; set; }

        /// <summary>Gets or sets a revision whose reachable commits are excluded.</summary>
        public string? ExcludeReachableFrom { get; set; }

        /// <summary>Gets or sets the maximum number of commits to return (<c>--max-count</c>).</summary>
        public int? MaxCount { get; set; }

        /// <summary>Gets or sets the number of commits to skip before starting output (<c>--skip</c>).</summary>
        public int? Skip { get; set; }

        /// <summary>Gets or sets a value indicating whether to follow only the first parent on merge commits (<c>--first-parent</c>).</summary>
        public bool FirstParentOnly { get; set; }

        /// <summary>Gets or sets a lower timestamp bound (<c>--since</c>).</summary>
        public DateTimeOffset? Since { get; set; }

        /// <summary>Gets or sets an upper timestamp bound (<c>--until</c>).</summary>
        public DateTimeOffset? Until { get; set; }

        /// <summary>Gets or sets a regex pattern filtering commits by author (<c>--author</c>).</summary>
        public string? AuthorPattern { get; set; }

        /// <summary>Gets or sets a nonempty list of pathspecs for history queries, or null for all paths.</summary>
        public IReadOnlyList<string>? PathSpec { get; set; }
    }

    /// <summary>Options for <c>git checkout</c>.</summary>
    public sealed class CheckoutOptions
    {
        /// <summary>Gets or sets a value indicating whether to force checkout, discarding local changes (<c>--force</c>).</summary>
        public bool Force { get; set; }

        /// <summary>Gets or sets a value indicating whether to create a new branch (<c>-b</c>).</summary>
        public bool CreateBranch { get; set; }

        /// <summary>Gets or sets an optional start point when <see cref="CreateBranch"/> is <see langword="true"/>.</summary>
        public string? StartPoint { get; set; }
    }

    /// <summary>Fast-forward policy for merge and pull operations.</summary>
    public enum FastForwardStrategy
    {
        /// <summary>Use Git's default merge behavior.</summary>
        Default,

        /// <summary>Always create a merge commit even if fast-forward is possible (<c>--no-ff</c>).</summary>
        NoFastForward,

        /// <summary>Abort unless the merge can be resolved as a fast-forward (<c>--ff-only</c>).</summary>
        FastForwardOnly
    }

    /// <summary>Options for <c>git merge</c>.</summary>
    public sealed class MergeOptions
    {
        /// <summary>Gets or sets the fast-forward strategy.</summary>
        public FastForwardStrategy FastForwardStrategy { get; set; } = FastForwardStrategy.Default;

        /// <summary>Gets or sets a value indicating whether to automatically commit on merge success. When <see langword="false"/>, passes <c>--no-commit</c>.</summary>
        public bool CommitOnSuccess { get; set; } = true;

        /// <summary>Gets or sets a value indicating whether to squash changes into the working tree without committing (<c>--squash</c>).</summary>
        public bool Squash { get; set; }

        /// <summary>Gets or sets an optional custom merge commit message (<c>-m</c>).</summary>
        public string? Message { get; set; }
    }

    /// <summary>Reset mode aligned with <c>LibGit2Sharp.ResetMode</c>.</summary>
    public enum ResetMode
    {
        /// <summary>Moves <c>HEAD</c> only; leaves index and working tree untouched (<c>--soft</c>).</summary>
        Soft,

        /// <summary>Moves <c>HEAD</c> and resets the index; leaves working tree untouched (<c>--mixed</c>).</summary>
        Mixed,

        /// <summary>Moves <c>HEAD</c> and resets both index and working tree (<c>--hard</c>).</summary>
        Hard
    }

    /// <summary>Rename and copy detection mode for diff operations.</summary>
    public enum RenameDetectionMode
    {
        /// <summary>Use Git's configured default behavior.</summary>
        Default,

        /// <summary>Disable rename detection (<c>--no-renames</c>) for maximum performance on large diffs.</summary>
        Disabled,

        /// <summary>Explicitly enable rename detection (<c>-M</c>).</summary>
        Renames,

        /// <summary>Enable rename and copy detection (<c>-C</c>).</summary>
        Copies
    }

    /// <summary>Change types to include in a diff.</summary>
    [Flags]
    public enum DiffFilter
    {
        /// <summary>Apply no filter.</summary>
        None = 0,
        /// <summary>Added paths (A).</summary>
        Added = 1,
        /// <summary>Copied paths (C).</summary>
        Copied = 2,
        /// <summary>Deleted paths (D).</summary>
        Deleted = 4,
        /// <summary>Modified paths (M).</summary>
        Modified = 8,
        /// <summary>Renamed paths (R).</summary>
        Renamed = 16,
        /// <summary>Paths whose type changed (T).</summary>
        TypeChanged = 32,
        /// <summary>Unmerged paths (U).</summary>
        Unmerged = 64,
        /// <summary>Unknown change types (X).</summary>
        Unknown = 128,
        /// <summary>Broken pairings (B).</summary>
        Broken = 256
    }

    /// <summary>Options for <c>git diff</c>.</summary>
    public sealed class DiffOptions
    {
        /// <summary>Gets or sets the ASCII-compatible encoding for the entire patch, including path headers. Defaults to UTF-8.</summary>
        public Encoding? PatchEncoding { get; set; }

        /// <summary>Gets or sets a value indicating whether to diff staged changes against <c>HEAD</c> (<c>--cached</c>).</summary>
        public bool Staged { get; set; }

        /// <summary>Gets or sets the number of unified diff context lines (<c>-U</c>).</summary>
        public int? ContextLines { get; set; }

        /// <summary>Gets or sets a value indicating whether to ignore whitespace changes (<c>-w</c>).</summary>
        public bool IgnoreWhitespace { get; set; }

        /// <summary>Gets or sets the rename/copy detection mode.</summary>
        public RenameDetectionMode RenameDetection { get; set; } = RenameDetectionMode.Default;

        /// <summary>
        /// Gets or sets an optional similarity threshold percentage (1-100) used when <see cref="RenameDetection"/>
        /// is <see cref="RenameDetectionMode.Renames"/> or <see cref="RenameDetectionMode.Copies"/>.
        /// </summary>
        public int? RenameSimilarityThreshold { get; set; }

        /// <summary>Gets or sets an optional Git <c>--diff-filter</c> string (for example, <c>AM</c> or <c>ACMRT</c>).</summary>
        public string? DiffFilter { get; set; }

        /// <summary>Gets or sets change types to include. Do not combine with a raw <see cref="DiffFilter"/> string.</summary>
        public DiffFilter ChangeKinds { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to use 3-dot merge-base syntax (<c>from...to</c>) when both revisions are specified.
        /// </summary>
        public bool UseMergeBase { get; set; }

        /// <summary>Gets or sets a nonempty list of pathspecs for the diff, or null for all paths.</summary>
        public IReadOnlyList<string>? PathSpec { get; set; }
    }

    /// <summary>Options for creating Git tags.</summary>
    public sealed class TagOptions
    {
        /// <summary>Gets or sets the target commit or revision to tag (defaults to <c>HEAD</c>).</summary>
        public string? Target { get; set; }

        /// <summary>Gets or sets a value indicating whether to overwrite an existing tag (<c>-f</c>).</summary>
        public bool Force { get; set; }
    }

    /// <summary>Options for <c>git stash push</c>.</summary>
    public sealed class StashOptions
    {
        /// <summary>Gets or sets a value indicating whether to include untracked files (<c>--include-untracked</c>).</summary>
        public bool IncludeUntracked { get; set; }

        /// <summary>Gets or sets a value indicating whether to include ignored and untracked files (<c>--all</c>).</summary>
        public bool IncludeIgnored { get; set; }

        /// <summary>Gets or sets a value indicating whether to keep staged changes in the index (<c>--keep-index</c>).</summary>
        public bool KeepIndex { get; set; }
    }
}
