using System;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Operations;
using GitWrapper.Options;

namespace GitWrapper
{
    /// <summary>Convenience queries for repository state and identity.</summary>
    public static class RepositoryExtensions
    {
        private static readonly string[] SymbolicHead = { "symbolic-ref", "-q", "HEAD" };

        /// <summary>Gets combined flags for a literal file path.</summary>
        public static Task<FileStatus> GetFileStatusAsync(this IGitRepository repo, string path, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).Index.GetFileStatusAsync(path, cancellationToken);

        /// <summary>Gets combined flags for a literal file path.</summary>
        public static FileStatus GetFileStatus(this IGitRepository repo, string path) =>
            SyncRunner.Run(() => repo.GetFileStatusAsync(path));

        /// <summary>Stages paths matching a Git pathspec.</summary>
        public static Task StageByPathSpecAsync(this IGitRepository repo, string pathSpec, StageOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).Index.StageByPathSpecAsync(pathSpec, options, cancellationToken);

        /// <summary>Stages paths matching a Git pathspec.</summary>
        public static void StageByPathSpec(this IGitRepository repo, string pathSpec, StageOptions? options = null) =>
            SyncRunner.Run(() => repo.StageByPathSpecAsync(pathSpec, options));

        /// <summary>Unstages paths matching a Git pathspec.</summary>
        public static Task UnstageByPathSpecAsync(this IGitRepository repo, string pathSpec, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).Index.UnstageByPathSpecAsync(pathSpec, cancellationToken);

        /// <summary>Unstages paths matching a Git pathspec.</summary>
        public static void UnstageByPathSpec(this IGitRepository repo, string pathSpec) =>
            SyncRunner.Run(() => repo.UnstageByPathSpecAsync(pathSpec));

        /// <summary>Gets the current local branch name, including before the first commit, or null when detached.</summary>
        public static async Task<string?> GetCurrentBranchNameAsync(this IGitRepository repo, CancellationToken cancellationToken = default)
        {
            Guard.NotNull(repo, nameof(repo));
            var result = await repo.ExecuteRawAsync(SymbolicHead, false, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 1)
            {
                return null;
            }

            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, SymbolicHead);
            }

            const string prefix = "refs/heads/";
            var name = result.StandardOutput.Trim();
            return name.StartsWith(prefix, StringComparison.Ordinal) ? name.Substring(prefix.Length) : null;
        }

        /// <summary>Gets the current branch name synchronously.</summary>
        public static string? GetCurrentBranchName(this IGitRepository repo) =>
            SyncRunner.Run(() => repo.GetCurrentBranchNameAsync());

        /// <summary>Gets the HEAD commit, or null before the first commit.</summary>
        public static Task<Commit?> GetHeadCommitAsync(this IGitRepository repo, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).Commits.LookupAsync("HEAD", cancellationToken);

        /// <summary>Gets the HEAD commit synchronously.</summary>
        public static Commit? GetHeadCommit(this IGitRepository repo) =>
            SyncRunner.Run(() => repo.GetHeadCommitAsync());

        /// <summary>Looks up a commit by revision, or returns null if absent.</summary>
        public static Task<Commit?> LookupCommitAsync(this IGitRepository repo, string revisionSpec, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).Commits.LookupAsync(revisionSpec, cancellationToken);

        /// <summary>Looks up a commit synchronously.</summary>
        public static Commit? LookupCommit(this IGitRepository repo, string revisionSpec) =>
            SyncRunner.Run(() => repo.LookupCommitAsync(revisionSpec));

        /// <summary>Gets the configured identity with the current local time, or null if incomplete.</summary>
        public static Task<Signature?> GetDefaultSignatureAsync(this IGitRepository repo, CancellationToken cancellationToken = default) =>
            Guard.NotNull(repo, nameof(repo)).Config.BuildSignatureAsync(DateTimeOffset.Now, cancellationToken);

        /// <summary>Gets the configured signature synchronously.</summary>
        public static Signature? GetDefaultSignature(this IGitRepository repo) =>
            SyncRunner.Run(() => repo.GetDefaultSignatureAsync());
    }
}
