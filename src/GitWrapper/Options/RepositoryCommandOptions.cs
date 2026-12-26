using System;
using System.Collections.Generic;
using GitWrapper.Credentials;

namespace GitWrapper.Options
{
    public sealed class InitOptions
    {
        public bool IsBare { get; set; }

        public string? InitialBranchName { get; set; }
    }

    public sealed class CloneOptions
    {
        public string? BranchName { get; set; }

        public bool IsBare { get; set; }

        public bool RecurseSubmodules { get; set; }

        public int? Depth { get; set; }

        public bool SingleBranch { get; set; }

        public GitCredentials? Credentials { get; set; }
    }

    public sealed class StatusOptions
    {
        public bool IncludeIgnored { get; set; }

        public bool IncludeUntracked { get; set; } = true;

        public IReadOnlyList<string>? PathSpec { get; set; }
    }

    public sealed class StageOptions
    {
        public bool IncludeIgnored { get; set; }

        public bool UpdateOnly { get; set; }
    }

    public sealed class CommitOptions
    {
        public bool AllowEmptyCommit { get; set; }

        public bool AmendPreviousCommit { get; set; }

        public bool PrettifyMessage { get; set; } = true;
    }

    public sealed class LogOptions
    {
        public string? IncludeReachableFrom { get; set; }

        public string? ExcludeReachableFrom { get; set; }

        public int? MaxCount { get; set; }

        public int? Skip { get; set; }

        public bool FirstParentOnly { get; set; }

        public DateTimeOffset? Since { get; set; }

        public DateTimeOffset? Until { get; set; }

        public string? AuthorPattern { get; set; }

        public IReadOnlyList<string>? PathSpec { get; set; }
    }

    public sealed class CheckoutOptions
    {
        public bool Force { get; set; }

        public bool CreateBranch { get; set; }

        public string? StartPoint { get; set; }
    }

    public enum FastForwardStrategy
    {
        Default,
        NoFastForward,
        FastForwardOnly
    }

    public sealed class MergeOptions
    {
        public FastForwardStrategy FastForwardStrategy { get; set; } = FastForwardStrategy.Default;

        public bool CommitOnSuccess { get; set; } = true;

        public bool Squash { get; set; }

        public string? Message { get; set; }
    }

    /// <summary>
    /// Reset mode aligned with LibGit2Sharp.ResetMode.
    /// </summary>
    public enum ResetMode
    {
        Soft,
        Mixed,
        Hard
    }

    public sealed class DiffOptions
    {
        public bool Staged { get; set; }

        public int? ContextLines { get; set; }

        public bool IgnoreWhitespace { get; set; }

        public IReadOnlyList<string>? PathSpec { get; set; }
    }

    public sealed class TagOptions
    {
        public string? Target { get; set; }

        public bool Force { get; set; }
    }

    public sealed class StashOptions
    {
        public bool IncludeUntracked { get; set; }

        public bool IncludeIgnored { get; set; }

        public bool KeepIndex { get; set; }
    }
}
