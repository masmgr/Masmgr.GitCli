using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Operations;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli
{
    /// <summary>
    /// Entry point for interacting with a Git repository via the Git CLI (powered by CliWrap).
    /// Designed as an async-first (with sync wrappers) replacement for LibGit2Sharp.Repository.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1506",
        Justification = "The public repository facade exposes all operation groups, options and result types for API compatibility.")]
    public sealed class GitRepository : IGitRepository, IRepositorySnapshotProvider
    {
        private readonly GitRepositoryContext _context;

        /// <inheritdoc />
        public string WorkingDirectory => _context.WorkingDirectory;

        /// <inheritdoc />
        public IndexOperations Index { get; }

        /// <inheritdoc />
        public CommitOperations Commits { get; }

        /// <inheritdoc />
        public BranchOperations Branches { get; }

        /// <inheritdoc />
        public TagOperations Tags { get; }

        /// <inheritdoc />
        public DiffOperations Diff { get; }

        /// <inheritdoc />
        public StashOperations Stashes { get; }

        /// <inheritdoc />
        public RemoteOperations Remotes => Network.Remotes;

        /// <inheritdoc />
        public NetworkOperations Network { get; }

        /// <inheritdoc />
        public ConfigOperations Config { get; }

        /// <inheritdoc />
        public ObjectOperations Objects { get; }

        /// <inheritdoc />
        public MaintenanceOperations Maintenance { get; }

        /// <inheritdoc />
        public SubmoduleOperations Submodules { get; }

        /// <inheritdoc />
        public WorktreeManagementOperations Worktrees { get; }

        /// <summary>
        /// Opens a <see cref="GitRepository"/> rooted at <paramref name="repositoryPath"/>.
        /// Validates the exact location. Use <see cref="OpenFrom"/> to search parent directories.
        /// </summary>
        /// <remarks>The directory and repository marker are checked before read limits and Git executable resolution.</remarks>
        /// <param name="repositoryPath">A worktree root, a discovered Git directory or a bare repository.</param>
        /// <param name="options">Optional configuration for git executable path, timeout, credentials, or custom executor.</param>
        public GitRepository(string repositoryPath, GitRepositoryOptions? options = null)
            : this(RepositoryDiscovery.OpenExact(repositoryPath, options))
        {
        }

        internal GitRepository(GitRepositoryContext context)
        {
            _context = context;

            Index = new IndexOperations(_context);
            Commits = new CommitOperations(_context);
            Branches = new BranchOperations(_context);
            Tags = new TagOperations(_context);
            Diff = new DiffOperations(_context);
            Stashes = new StashOperations(_context);
            Network = new NetworkOperations(_context);
            Config = new ConfigOperations(_context);
            Objects = new ObjectOperations(_context);
            Maintenance = new MaintenanceOperations(_context);
            Submodules = new SubmoduleOperations(_context);
            Worktrees = new WorktreeManagementOperations(_context);
        }

        #region Static Factory & Discovery Methods

        /// <summary>Initializes a new Git repository at <paramref name="path"/> (<c>git init</c>).</summary>
        public static async Task<GitRepository> InitAsync(
            string path,
            InitOptions? initOptions = null,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default) =>
            new GitRepository(await RepositoryFactory.InitAsync(path, initOptions, repositoryOptions, cancellationToken).ConfigureAwait(false));

        /// <summary>Synchronous wrapper for <see cref="InitAsync"/>.</summary>
        public static GitRepository Init(
            string path,
            InitOptions? initOptions = null,
            GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => InitAsync(path, initOptions, repositoryOptions));

        /// <summary>Clones a remote or local Git repository into <paramref name="workdirPath"/> (<c>git clone</c>).</summary>
        public static async Task<GitRepository> CloneAsync(
            string sourceUrl,
            string workdirPath,
            CloneOptions? cloneOptions = null,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default) =>
            new GitRepository(await RepositoryFactory.CloneAsync(sourceUrl, workdirPath, cloneOptions, repositoryOptions, cancellationToken).ConfigureAwait(false));

        /// <summary>Synchronous wrapper for <see cref="CloneAsync"/>.</summary>
        public static GitRepository Clone(
            string sourceUrl,
            string workdirPath,
            CloneOptions? cloneOptions = null,
            GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => CloneAsync(sourceUrl, workdirPath, cloneOptions, repositoryOptions));

        /// <summary>Discovers the enclosing Git directory, or returns null if none is found. Other Git failures propagate.</summary>
        public static Task<string?> DiscoverAsync(
            string startingPath,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default) =>
            RepositoryDiscovery.DiscoverAsync(startingPath, repositoryOptions, cancellationToken);

        /// <summary>Synchronous wrapper for <see cref="DiscoverAsync"/>.</summary>
        public static string? Discover(string startingPath, GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => DiscoverAsync(startingPath, repositoryOptions));

        /// <summary>Opens the enclosing repository from an existing file or directory, throwing if none is found.</summary>
        public static async Task<GitRepository> OpenFromAsync(
            string startingPath, GitRepositoryOptions? repositoryOptions = null, CancellationToken cancellationToken = default)
        {
            Guard.FilePath(startingPath, nameof(startingPath));
            return await TryOpenFromAsync(startingPath, repositoryOptions, cancellationToken).ConfigureAwait(false)
                ?? throw new RepositoryNotFoundException("No Git repository found at the specified location.");
        }

        /// <summary>Opens the enclosing repository, returning null for an absent path or repository. Git failures propagate.</summary>
        public static async Task<GitRepository?> TryOpenFromAsync(
            string startingPath, GitRepositoryOptions? repositoryOptions = null, CancellationToken cancellationToken = default)
        {
            var context = await RepositoryDiscovery.TryOpenFromAsync(startingPath, repositoryOptions, cancellationToken).ConfigureAwait(false);
            return context == null ? null : new GitRepository(context);
        }

        /// <summary>Tries to open the enclosing repository from a file or directory.</summary>
        public static bool TryOpenFrom(string startingPath, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out GitRepository? repository, GitRepositoryOptions? repositoryOptions = null)
        {
            repository = SyncRunner.Run(() => TryOpenFromAsync(startingPath, repositoryOptions));
            return repository != null;
        }

        /// <summary>Synchronous wrapper for <see cref="OpenFromAsync"/>.</summary>
        public static GitRepository OpenFrom(string startingPath, GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => OpenFromAsync(startingPath, repositoryOptions));

        /// <summary>Checks whether a repository can be discovered from this file or directory, including ancestors.</summary>
        public static async Task<bool> IsInsideRepositoryAsync(
            string path, GitRepositoryOptions? repositoryOptions = null, CancellationToken cancellationToken = default) =>
            await DiscoverAsync(path, repositoryOptions, cancellationToken).ConfigureAwait(false) != null;

        /// <summary>Synchronous wrapper for <see cref="IsInsideRepositoryAsync"/>.</summary>
        public static bool IsInsideRepository(string path, GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => IsInsideRepositoryAsync(path, repositoryOptions));

        /// <summary>Checks the exact worktree root or Git directory. Git configuration errors propagate.</summary>
        /// <remarks>A missing repository marker returns false before options are evaluated.</remarks>
        public static Task<bool> IsValidAsync(
            string path,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default) =>
            RepositoryDiscovery.IsValidAsync(path, repositoryOptions, cancellationToken);

        /// <summary>Synchronous wrapper for <see cref="IsValidAsync"/>.</summary>
        public static bool IsValid(string path, GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => IsValidAsync(path, repositoryOptions));

        #endregion

        #region Repository Info & Head

        /// <inheritdoc />
        public Task<RepositoryInformation> GetInfoAsync(CancellationToken cancellationToken = default) =>
            RepositoryInfoReader.GetInfoAsync(_context, cancellationToken);

        /// <inheritdoc />
        public RepositoryInformation GetInfo() => SyncRunner.Run(() => GetInfoAsync());

        /// <inheritdoc />
        public Task<RepositorySnapshot> GetSnapshotAsync(StatusOptions? options = null, CancellationToken cancellationToken = default) =>
            RepositorySnapshotReader.GetSnapshotAsync(_context, options, cancellationToken);

        /// <inheritdoc />
        public RepositorySnapshot GetSnapshot(StatusOptions? options = null) => SyncRunner.Run(() => GetSnapshotAsync(options));

        internal Task<string?> ReadBranchNameAsync(CancellationToken cancellationToken) =>
            RevisionResolver.GetCurrentBranchNameAsync(_context, cancellationToken);

        /// <inheritdoc />
        public Task<Branch?> GetHeadAsync(CancellationToken cancellationToken = default) =>
            RepositoryInfoReader.GetHeadAsync(_context, cancellationToken);

        /// <inheritdoc />
        public Branch? GetHead() => SyncRunner.Run(() => GetHeadAsync());

        #endregion

        #region Convenience Shortcuts (LibGit2Sharp-style)

        /// <inheritdoc />
        public Task<RepositoryStatus> RetrieveStatusAsync(StatusOptions? options = null, CancellationToken cancellationToken = default) =>
            Index.RetrieveStatusAsync(options, cancellationToken);

        /// <inheritdoc />
        public RepositoryStatus RetrieveStatus(StatusOptions? options = null) =>
            Index.RetrieveStatus(options);

        /// <inheritdoc />
        public Task StageAsync(string path, StageOptions? options = null, CancellationToken cancellationToken = default) =>
            Index.StageAsync(path, options, cancellationToken);

        /// <inheritdoc />
        public void Stage(string path, StageOptions? options = null) =>
            Index.Stage(path, options);

        /// <inheritdoc />
        public Task StageAsync(IEnumerable<string> paths, StageOptions? options = null, CancellationToken cancellationToken = default) =>
            Index.StageAsync(paths, options, cancellationToken);

        /// <inheritdoc />
        public void Stage(IEnumerable<string> paths, StageOptions? options = null) =>
            Index.Stage(paths, options);

        /// <inheritdoc />
        public Task StageAllAsync(CancellationToken cancellationToken = default) =>
            Index.StageAllAsync(cancellationToken);

        /// <inheritdoc />
        public void StageAll() => Index.StageAll();

        /// <inheritdoc />
        public Task UnstageAsync(string path, CancellationToken cancellationToken = default) =>
            Index.UnstageAsync(path, cancellationToken);

        /// <inheritdoc />
        public void Unstage(string path) => Index.Unstage(path);

        /// <inheritdoc />
        public Task UnstageAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default) =>
            Index.UnstageAsync(paths, cancellationToken);

        /// <inheritdoc />
        public void Unstage(IEnumerable<string> paths) => Index.Unstage(paths);

        /// <inheritdoc />
        public Task<Commit> CommitAsync(
            string message,
            Signature? author = null,
            Signature? committer = null,
            CommitOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Commits.CommitAsync(message, author, committer, options, cancellationToken);

        /// <inheritdoc />
        public Commit Commit(
            string message,
            Signature? author = null,
            Signature? committer = null,
            CommitOptions? options = null) =>
            Commits.Commit(message, author, committer, options);

        /// <inheritdoc />
        public Task CheckoutAsync(
            string branchOrCommit,
            CheckoutOptions? options = null,
            CancellationToken cancellationToken = default) =>
            CheckoutOperations.CheckoutAsync(_context, branchOrCommit, options, cancellationToken);

        /// <inheritdoc />
        public void Checkout(string branchOrCommit, CheckoutOptions? options = null) =>
            SyncRunner.Run(() => CheckoutAsync(branchOrCommit, options));

        /// <inheritdoc />
        public Task CheckoutPathsAsync(
            string committishOrBranchSpec,
            IEnumerable<string> paths,
            CancellationToken cancellationToken = default) =>
            CheckoutOperations.CheckoutPathsAsync(_context, committishOrBranchSpec, paths, cancellationToken);

        /// <inheritdoc />
        public void CheckoutPaths(string committishOrBranchSpec, IEnumerable<string> paths) =>
            SyncRunner.Run(() => CheckoutPathsAsync(committishOrBranchSpec, paths));

        /// <inheritdoc />
        public Task<MergeResult> MergeAsync(
            string branchOrCommit,
            Signature? merger = null,
            MergeOptions? options = null,
            CancellationToken cancellationToken = default) =>
            HistoryEditOperations.MergeAsync(_context, branchOrCommit, merger, options, cancellationToken);

        /// <inheritdoc />
        public MergeResult Merge(string branchOrCommit, Signature? merger = null, MergeOptions? options = null) =>
            SyncRunner.Run(() => MergeAsync(branchOrCommit, merger, options));

        /// <inheritdoc />
        public Task AbortMergeAsync(CancellationToken cancellationToken = default) =>
            HistoryEditOperations.AbortMergeAsync(_context, cancellationToken);

        /// <inheritdoc />
        public void AbortMerge() => SyncRunner.Run(() => AbortMergeAsync());

        /// <inheritdoc />
        public Task<MergeResult> CherryPickAsync(
            string committish,
            Signature? committer = null,
            CherryPickOptions? options = null,
            CancellationToken cancellationToken = default) =>
            HistoryEditOperations.CherryPickAsync(_context, committish, committer, options, cancellationToken);

        /// <inheritdoc />
        public MergeResult CherryPick(string committish, Signature? committer = null, CherryPickOptions? options = null) =>
            SyncRunner.Run(() => CherryPickAsync(committish, committer, options));

        /// <inheritdoc />
        public Task AbortCherryPickAsync(CancellationToken cancellationToken = default) =>
            HistoryEditOperations.AbortCherryPickAsync(_context, cancellationToken);

        /// <inheritdoc />
        public void AbortCherryPick() => SyncRunner.Run(() => AbortCherryPickAsync());

        /// <inheritdoc />
        public Task ContinueCherryPickAsync(CancellationToken cancellationToken = default) =>
            HistoryEditOperations.ContinueCherryPickAsync(_context, cancellationToken);

        /// <inheritdoc />
        public void ContinueCherryPick() => SyncRunner.Run(() => ContinueCherryPickAsync());

        /// <inheritdoc />
        public Task<MergeResult> RevertAsync(
            string committish,
            Signature? committer = null,
            RevertOptions? options = null,
            CancellationToken cancellationToken = default) =>
            HistoryEditOperations.RevertAsync(_context, committish, committer, options, cancellationToken);

        /// <inheritdoc />
        public MergeResult Revert(string committish, Signature? committer = null, RevertOptions? options = null) =>
            SyncRunner.Run(() => RevertAsync(committish, committer, options));

        /// <inheritdoc />
        public Task AbortRevertAsync(CancellationToken cancellationToken = default) =>
            HistoryEditOperations.AbortRevertAsync(_context, cancellationToken);

        /// <inheritdoc />
        public void AbortRevert() => SyncRunner.Run(() => AbortRevertAsync());

        /// <inheritdoc />
        public Task ContinueRevertAsync(CancellationToken cancellationToken = default) =>
            HistoryEditOperations.ContinueRevertAsync(_context, cancellationToken);

        /// <inheritdoc />
        public void ContinueRevert() => SyncRunner.Run(() => ContinueRevertAsync());

        /// <inheritdoc />
        public Task<MergeResult> RebaseAsync(
            string upstream,
            RebaseOptions? options = null,
            CancellationToken cancellationToken = default) =>
            HistoryEditOperations.RebaseAsync(_context, upstream, options, cancellationToken);

        /// <inheritdoc />
        public MergeResult Rebase(string upstream, RebaseOptions? options = null) =>
            SyncRunner.Run(() => RebaseAsync(upstream, options));

        /// <inheritdoc />
        public Task AbortRebaseAsync(CancellationToken cancellationToken = default) =>
            HistoryEditOperations.AbortRebaseAsync(_context, cancellationToken);

        /// <inheritdoc />
        public void AbortRebase() => SyncRunner.Run(() => AbortRebaseAsync());

        /// <inheritdoc />
        public Task ContinueRebaseAsync(CancellationToken cancellationToken = default) =>
            HistoryEditOperations.ContinueRebaseAsync(_context, cancellationToken);

        /// <inheritdoc />
        public void ContinueRebase() => SyncRunner.Run(() => ContinueRebaseAsync());

        /// <inheritdoc />
        public Task<IReadOnlyList<BlameLine>> BlameAsync(
            string filePath,
            BlameOptions? options = null,
            CancellationToken cancellationToken = default) =>
            BlameOperations.BlameAsync(_context, filePath, options, cancellationToken);

        /// <inheritdoc />
        public IReadOnlyList<BlameLine> Blame(string filePath, BlameOptions? options = null) =>
            SyncRunner.Run(() => BlameAsync(filePath, options));

        /// <inheritdoc />
        public Task ResetAsync(
            ResetMode resetMode,
            string? committish = null,
            CancellationToken cancellationToken = default) =>
            CheckoutOperations.ResetAsync(_context, resetMode, committish, cancellationToken);

        /// <inheritdoc />
        public void Reset(ResetMode resetMode, string? committish = null) =>
            SyncRunner.Run(() => ResetAsync(resetMode, committish));

        /// <inheritdoc />
        public async Task<GitCommandResult> ExecuteRawAsync(
            IReadOnlyList<string> arguments,
            bool throwOnNonZeroExitCode = true,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNull(arguments, nameof(arguments));
            if (arguments.Count == 0)
            {
                throw new ArgumentException("A Git command is required.", nameof(arguments));
            }

            // Arbitrary Git options can turn a normally read-only command into a write.
            return await _context.RunExclusiveAsync(
                arguments,
                throwOnNonZeroExitCode: throwOnNonZeroExitCode,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public GitCommandResult ExecuteRaw(IReadOnlyList<string> arguments, bool throwOnNonZeroExitCode = true) =>
            SyncRunner.Run(() => ExecuteRawAsync(arguments, throwOnNonZeroExitCode));

        #endregion
    }
}
