using System.Collections.Generic;
using System.Text;
using Masmgr.GitCli.Credentials;

namespace Masmgr.GitCli.Options
{
    /// <summary>Archive output format for <c>git archive</c>.</summary>
    public enum ArchiveFormat
    {
        /// <summary>ZIP archive (<c>--format=zip</c>).</summary>
        Zip,

        /// <summary>TAR archive (<c>--format=tar</c>).</summary>
        Tar
    }

    /// <summary>Options for <c>git archive</c>.</summary>
    public sealed class ArchiveOptions
    {
        /// <summary>Gets or sets the archive format. Defaults to <see cref="ArchiveFormat.Zip"/>.</summary>
        public ArchiveFormat Format { get; set; } = ArchiveFormat.Zip;

        /// <summary>Gets or sets an optional path prefix prepended to every entry in the archive (<c>--prefix</c>).</summary>
        public string? Prefix { get; set; }

        /// <summary>Gets or sets a nonempty list of pathspecs for the archive, or null for the entire tree.</summary>
        public IReadOnlyList<string>? PathSpec { get; set; }
    }

    /// <summary>Options for <c>git blame</c>.</summary>
    public sealed class BlameOptions
    {
        /// <summary>Gets or sets the ASCII-compatible encoding for source lines, leaving metadata in UTF-8. Defaults to UTF-8.</summary>
        public Encoding? ContentEncoding { get; set; }

        /// <summary>Gets or sets an optional revision spec to blame at (defaults to <c>HEAD</c> / working tree).</summary>
        public string? RevisionSpec { get; set; }

        /// <summary>Gets or sets an optional 1-based start line for range blame (<c>-L start,end</c>).</summary>
        public int? StartLine { get; set; }

        /// <summary>Gets or sets an optional 1-based end line for range blame (<c>-L start,end</c>).</summary>
        public int? EndLine { get; set; }

        /// <summary>Gets or sets a value indicating whether to ignore whitespace changes (<c>-w</c>).</summary>
        public bool IgnoreWhitespace { get; set; }
    }

    /// <summary>Options for <c>git cherry-pick</c>.</summary>
    public sealed class CherryPickOptions
    {
        /// <summary>Gets or sets a value indicating whether to apply changes without committing (<c>--no-commit</c>).</summary>
        public bool NoCommit { get; set; }

        /// <summary>Gets or sets an optional 1-based mainline parent number for cherry-picking merge commits (<c>-m</c>).</summary>
        public int? MainlineParentNumber { get; set; }
    }

    /// <summary>Options for <c>git revert</c>.</summary>
    public sealed class RevertOptions
    {
        /// <summary>Gets or sets a value indicating whether to apply revert changes without committing (<c>--no-commit</c>).</summary>
        public bool NoCommit { get; set; }

        /// <summary>Gets or sets an optional 1-based mainline parent number for reverting merge commits (<c>-m</c>).</summary>
        public int? MainlineParentNumber { get; set; }
    }

    /// <summary>Options for <c>git rebase</c>.</summary>
    public sealed class RebaseOptions
    {
        /// <summary>Gets or sets an optional <c>--onto</c> target commit or branch.</summary>
        public string? Onto { get; set; }

        /// <summary>Gets or sets a value indicating whether to stash and reapply dirty working tree changes automatically (<c>--autostash</c>).</summary>
        public bool AutoStash { get; set; }
    }

    /// <summary>Options for <c>git clean</c>.</summary>
    public sealed class CleanOptions
    {
        /// <summary>Gets or sets a value indicating whether to remove untracked directories as well (<c>-d</c>).</summary>
        public bool IncludeDirectories { get; set; }

        /// <summary>Gets or sets a value indicating whether to remove ignored files as well (<c>-x</c>).</summary>
        public bool IncludeIgnored { get; set; }

        /// <summary>Gets or sets a value indicating whether to remove only ignored files (<c>-X</c>).</summary>
        public bool OnlyIgnored { get; set; }

        /// <summary>Gets or sets a value indicating whether to perform a dry run without deleting files (<c>-n</c>).</summary>
        public bool DryRun { get; set; }

        /// <summary>Gets or sets the pathspecs to clean. Null selects the whole worktree. An empty list selects nothing.</summary>
        public IReadOnlyList<string>? PathSpec { get; set; }
    }

    /// <summary>Options for <c>git submodule update</c>.</summary>
    public sealed class SubmoduleUpdateOptions
    {
        /// <summary>Gets or sets a value indicating whether to initialize uninitialized submodules (<c>--init</c>).</summary>
        public bool Init { get; set; } = true;

        /// <summary>Gets or sets a value indicating whether to recurse into nested submodules (<c>--recursive</c>).</summary>
        public bool Recursive { get; set; }

        /// <summary>Gets or sets a value indicating whether to fetch and integrate the latest remote tracking branch (<c>--remote</c>).</summary>
        public bool Remote { get; set; }

        /// <summary>Gets or sets optional credentials for remote submodule fetches.</summary>
        public GitCredentials? Credentials { get; set; }
    }

    /// <summary>Options for <c>git worktree add</c>.</summary>
    public sealed class WorktreeAddOptions
    {
        /// <summary>Gets or sets an optional new branch name to create (<c>-b</c>).</summary>
        public string? NewBranchName { get; set; }

        /// <summary>Gets or sets a value indicating whether to detach <c>HEAD</c> in the new worktree (<c>--detach</c>).</summary>
        public bool Detach { get; set; }

        /// <summary>Gets or sets a value indicating whether to force creation even if the branch is already checked out (<c>--force</c>).</summary>
        public bool Force { get; set; }
    }
}
