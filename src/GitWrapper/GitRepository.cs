using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Operations;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper
{
    /// <summary>
    /// Entry point for interacting with a Git repository via the Git CLI (powered by CliWrap).
    /// Designed as an async-first (with sync wrappers) replacement for LibGit2Sharp.Repository.
    /// </summary>
    public sealed class GitRepository : IGitRepository, IRepositorySnapshotProvider
    {
        private static readonly string[] RevParseGitDirArgs = { "rev-parse", "--git-dir" };
        private static readonly string[] RevParseTopLevelArgs = { "rev-parse", "--show-toplevel" };
        private static readonly string[] HeadInfoArgs = { "rev-parse", "--git-dir", "--is-bare-repository", "--symbolic-full-name", "--verify", "--quiet", "HEAD" };

        private readonly GitRepositoryContext _context;
        private readonly WorktreeOperations _worktree;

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
        public RemoteOperations Remotes { get; }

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
        /// <param name="repositoryPath">A worktree root, a discovered Git directory or a bare repository.</param>
        /// <param name="options">Optional configuration for git executable path, timeout, credentials, or custom executor.</param>
        public GitRepository(string repositoryPath, GitRepositoryOptions? options = null)
            : this(OpenExact(repositoryPath, options))
        {
        }

        private static GitRepositoryContext OpenExact(string repositoryPath, GitRepositoryOptions? options)
        {
            Guard.NotNullOrWhiteSpace(repositoryPath, nameof(repositoryPath), "Repository path cannot be empty.");

            var fullPath = Path.GetFullPath(repositoryPath);
            if (!Directory.Exists(fullPath))
            {
                throw new DirectoryNotFoundException($"Repository directory does not exist: '{fullPath}'.");
            }

            if (!IsValid(fullPath, options))
            {
                throw new RepositoryNotFoundException($"No Git repository at '{fullPath}'. Use OpenFrom to search parent directories.");
            }

            return CreateContext(RepositoryPaths.WorkingRoot(fullPath), options);
        }

        private static GitRepositoryContext CreateContext(string root, GitRepositoryOptions? options) =>
            new GitRepositoryContext(root, CreateExecutor(options), options?.DefaultCredentials,
                options?.MaxConcurrentReads ?? GitRepositoryOptions.DefaultMaxConcurrentReads,
                options?.MaxBlobSizeBytes, options?.MaxBatchSizeBytes);

        internal GitRepository(GitRepositoryContext context)
        {
            _context = context;
            _worktree = new WorktreeOperations(_context);

            Index = new IndexOperations(_context);
            Commits = new CommitOperations(_context);
            Branches = new BranchOperations(_context);
            Tags = new TagOperations(_context);
            Diff = new DiffOperations(_context);
            Stashes = new StashOperations(_context);
            Remotes = new RemoteOperations(_context);
            Network = new NetworkOperations(_context, Remotes);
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
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(path, nameof(path), "Path cannot be empty.");

            var fullPath = Path.GetFullPath(path);
            Directory.CreateDirectory(fullPath);

            initOptions ??= new InitOptions();
            var args = new List<string> { "init" };
            if (initOptions.IsBare)
            {
                args.Add("--bare");
            }

            if (!string.IsNullOrWhiteSpace(initOptions.InitialBranchName))
            {
                args.Add("--initial-branch=" + initOptions.InitialBranchName);
            }

            args.Add(fullPath);

            var context = CreateContext(fullPath, repositoryOptions);
            using var lease = await context.EnterAsync(args, cancellationToken).ConfigureAwait(false);
            await context.Executor.ExecuteAsync(new GitCommandRequest(args), cancellationToken).ConfigureAwait(false);

            return new GitRepository(context);
        }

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
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(sourceUrl, nameof(sourceUrl), "Source URL cannot be empty.");
            Guard.NotNullOrWhiteSpace(workdirPath, nameof(workdirPath), "Working directory path cannot be empty.");

            var fullPath = Path.GetFullPath(workdirPath);
            cloneOptions ??= new CloneOptions();

            var args = new List<string> { "clone" };
            if (cloneOptions.IsBare)
            {
                args.Add("--bare");
            }

            if (!string.IsNullOrWhiteSpace(cloneOptions.BranchName))
            {
                args.Add("--branch");
                args.Add(cloneOptions.BranchName!);
            }

            if (cloneOptions.RecurseSubmodules)
            {
                args.Add("--recurse-submodules");
            }

            if (cloneOptions.Depth.HasValue)
            {
                args.Add("--depth=" + cloneOptions.Depth.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (cloneOptions.SingleBranch)
            {
                args.Add("--single-branch");
            }

            if (cloneOptions.Progress != null)
            {
                args.Add("--progress");
            }

            args.Add("--");
            args.Add(sourceUrl);
            args.Add(fullPath);

            var context = CreateContext(fullPath, repositoryOptions);
            var credentials = cloneOptions.Credentials ?? repositoryOptions?.DefaultCredentials;

            using var lease = await context.EnterAsync(args, cancellationToken).ConfigureAwait(false);
            await context.Executor.ExecuteAsync(
                new GitCommandRequest(args, credentials: credentials, progress: cloneOptions.Progress),
                cancellationToken).ConfigureAwait(false);

            return new GitRepository(context);
        }

        /// <summary>Synchronous wrapper for <see cref="CloneAsync"/>.</summary>
        public static GitRepository Clone(
            string sourceUrl,
            string workdirPath,
            CloneOptions? cloneOptions = null,
            GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => CloneAsync(sourceUrl, workdirPath, cloneOptions, repositoryOptions));

        /// <summary>Discovers the enclosing Git directory, or returns null if none is found. Other Git failures propagate.</summary>
        public static async Task<string?> DiscoverAsync(
            string startingPath,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(startingPath))
            {
                return null;
            }

            var fullPath = Path.GetFullPath(startingPath);
            if (File.Exists(fullPath))
            {
                fullPath = Path.GetDirectoryName(fullPath) ?? fullPath;
            }

            if (!Directory.Exists(fullPath))
            {
                return null;
            }

            var context = CreateContext(RepositoryPaths.WorkingRoot(fullPath), repositoryOptions);
            using var lease = await context.EnterAsync(RevParseGitDirArgs, cancellationToken).ConfigureAwait(false);
            var result = await context.Executor.ExecuteAsync(
                new GitCommandRequest(RevParseGitDirArgs, fullPath, throwOnNonZeroExitCode: false),
                cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (result.ExitCode == GitException.FatalExitCode &&
                    (result.StandardError.StartsWith("fatal: not a git repository (or any of the parent directories)", StringComparison.Ordinal) ||
                     result.StandardError.StartsWith("fatal: not a git repository (or any parent up to mount point ", StringComparison.Ordinal)))
                {
                    return null;
                }

                throw GitRepositoryContext.CreateClassifiedException(result, RevParseGitDirArgs);
            }

            var gitDir = result.StandardOutput.TrimEnd(ParserPrimitives.LineSeparators);
            if (string.IsNullOrEmpty(gitDir))
            {
                throw new InvalidDataException("Git returned an empty repository path.");
            }

            return ResolveRelativePath(fullPath, gitDir);
        }

        /// <summary>Synchronous wrapper for <see cref="DiscoverAsync"/>.</summary>
        public static string? Discover(string startingPath, GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => DiscoverAsync(startingPath, repositoryOptions));

        /// <summary>Opens the enclosing repository from an existing file or directory, throwing if none is found.</summary>
        public static async Task<GitRepository> OpenFromAsync(
            string startingPath, GitRepositoryOptions? repositoryOptions = null, CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(startingPath, nameof(startingPath));
            return await TryOpenFromAsync(startingPath, repositoryOptions, cancellationToken).ConfigureAwait(false)
                ?? throw new RepositoryNotFoundException("No Git repository found at the specified location.");
        }

        /// <summary>Opens the enclosing repository, returning null for an absent path or repository. Git failures propagate.</summary>
        public static async Task<GitRepository?> TryOpenFromAsync(
            string startingPath, GitRepositoryOptions? repositoryOptions = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var gitDir = await DiscoverAsync(startingPath, repositoryOptions, cancellationToken).ConfigureAwait(false);
            if (gitDir == null)
            {
                return null;
            }

            var path = File.Exists(startingPath) ? Path.GetDirectoryName(Path.GetFullPath(startingPath)) : startingPath;
            var root = RepositoryPaths.WorkingRoot(Path.GetFullPath(path ?? gitDir), gitDir);
            return new GitRepository(CreateContext(root, repositoryOptions));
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
        public static async Task<bool> IsValidAsync(
            string path,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            if (!Directory.Exists(path))
            {
                return false;
            }

            var fullPath = Path.GetFullPath(path);
            var marker = Path.Combine(fullPath, ".git");
            if (!Directory.Exists(marker) && !File.Exists(marker) && !File.Exists(Path.Combine(fullPath, "HEAD")))
            {
                return false;
            }

            var gitDir = await DiscoverAsync(fullPath, repositoryOptions, cancellationToken).ConfigureAwait(false);
            return gitDir != null && (File.Exists(marker) || RepositoryPaths.SameDirectory(gitDir, marker) ||
                RepositoryPaths.SameDirectory(gitDir, fullPath));
        }

        /// <summary>Synchronous wrapper for <see cref="IsValidAsync"/>.</summary>
        public static bool IsValid(string path, GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => IsValidAsync(path, repositoryOptions));

        #endregion

        #region Repository Info & Head

        /// <inheritdoc />
        public async Task<RepositoryInformation> GetInfoAsync(CancellationToken cancellationToken = default)
        {
            var infoRes = await _context.RunAsync(
                HeadInfoArgs, throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!infoRes.IsSuccess && (!infoRes.IsQuietMiss ||
                !await RevisionResolver.IsUnbornHeadAsync(_context, cancellationToken).ConfigureAwait(false)))
            {
                throw GitRepositoryContext.CreateClassifiedException(infoRes, HeadInfoArgs);
            }

            var infoLines = infoRes.StandardOutput.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            var gitDirRaw = infoLines.Length > 0 ? infoLines[0].Trim() : ".git";
            var gitDir = ResolveRelativePath(WorkingDirectory, gitDirRaw);

            var isBare = infoLines.Length > 1 &&
                         string.Equals(infoLines[1].Trim(), "true", StringComparison.OrdinalIgnoreCase);

            string? workDir = null;
            if (!isBare)
            {
                var topLevelRes = await _context.RunAsync(
                    RevParseTopLevelArgs,
                    throwOnNonZeroExitCode: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!topLevelRes.IsSuccess)
                {
                    throw GitRepositoryContext.CreateClassifiedException(topLevelRes, RevParseTopLevelArgs);
                }
                workDir = Path.GetFullPath(topLevelRes.StandardOutput.TrimEnd(ParserPrimitives.LineSeparators));
            }

            var isHeadUnborn = !infoRes.IsSuccess;
            var isHeadDetached = !isHeadUnborn && infoLines.Length > 2 && infoLines[2] == "HEAD";
            return new RepositoryInformation(gitDir, workDir, isBare, isHeadDetached, isHeadUnborn);
        }

        /// <inheritdoc />
        public RepositoryInformation GetInfo() => SyncRunner.Run(() => GetInfoAsync());

        /// <inheritdoc />
        public async Task<RepositorySnapshot> GetSnapshotAsync(StatusOptions? options = null, CancellationToken cancellationToken = default)
        {
            var info = await GetInfoAsync(cancellationToken).ConfigureAwait(false);
            RepositoryStatus? status = null;
            Branch? head;
            if (info.IsBare)
            {
                head = await GetHeadAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                status = await RetrieveStatusAsync(options, cancellationToken).ConfigureAwait(false);
                var name = status.BranchName;
                head = new Branch(name ?? "(no branch)", name == null ? "HEAD" : "refs/heads/" + name,
                    status.HeadCommitId, false, true, status.UpstreamBranchName, status.AheadBy, status.BehindBy);
                info = new RepositoryInformation(info.Path, info.WorkingDirectory, false, name == null, status.HeadCommitId == null);
            }

            var signature = await this.GetDefaultSignatureAsync(cancellationToken).ConfigureAwait(false);
            return new RepositorySnapshot(info, head, status, signature);
        }

        /// <inheritdoc />
        public RepositorySnapshot GetSnapshot(StatusOptions? options = null) => SyncRunner.Run(() => GetSnapshotAsync(options));

        /// <inheritdoc />
        public async Task<Branch?> GetHeadAsync(CancellationToken cancellationToken = default)
        {
            var name = await this.GetCurrentBranchNameAsync(cancellationToken).ConfigureAwait(false);
            if (name != null)
            {
                var canonical = "refs/heads/" + name;
                return await Branches.GetAsync(canonical, cancellationToken).ConfigureAwait(false)
                    ?? new Branch(name, canonical, null, isRemote: false, isCurrentRepositoryHead: true);
            }

            // Detached HEAD fallback
            var headCommit = await Commits.ResolveIdAsync("HEAD", cancellationToken).ConfigureAwait(false);
            return headCommit != null
                ? new Branch("(no branch)", "HEAD", headCommit, isRemote: false, isCurrentRepositoryHead: true)
                : null;
        }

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
            _worktree.CheckoutAsync(branchOrCommit, options, cancellationToken);

        /// <inheritdoc />
        public void Checkout(string branchOrCommit, CheckoutOptions? options = null) =>
            SyncRunner.Run(() => CheckoutAsync(branchOrCommit, options));

        /// <inheritdoc />
        public Task CheckoutPathsAsync(
            string committishOrBranchSpec,
            IEnumerable<string> paths,
            CancellationToken cancellationToken = default) =>
            _worktree.CheckoutPathsAsync(committishOrBranchSpec, paths, cancellationToken);

        /// <inheritdoc />
        public void CheckoutPaths(string committishOrBranchSpec, IEnumerable<string> paths) =>
            SyncRunner.Run(() => CheckoutPathsAsync(committishOrBranchSpec, paths));

        /// <inheritdoc />
        public Task<MergeResult> MergeAsync(
            string branchOrCommit,
            Signature? merger = null,
            MergeOptions? options = null,
            CancellationToken cancellationToken = default) =>
            _worktree.MergeAsync(branchOrCommit, merger, options, cancellationToken);

        /// <inheritdoc />
        public MergeResult Merge(string branchOrCommit, Signature? merger = null, MergeOptions? options = null) =>
            SyncRunner.Run(() => MergeAsync(branchOrCommit, merger, options));

        /// <inheritdoc />
        public Task AbortMergeAsync(CancellationToken cancellationToken = default) =>
            _worktree.AbortMergeAsync(cancellationToken);

        /// <inheritdoc />
        public void AbortMerge() => SyncRunner.Run(() => AbortMergeAsync());

        /// <inheritdoc />
        public Task<MergeResult> CherryPickAsync(
            string committish,
            Signature? committer = null,
            CherryPickOptions? options = null,
            CancellationToken cancellationToken = default) =>
            _worktree.CherryPickAsync(committish, committer, options, cancellationToken);

        /// <inheritdoc />
        public MergeResult CherryPick(string committish, Signature? committer = null, CherryPickOptions? options = null) =>
            SyncRunner.Run(() => CherryPickAsync(committish, committer, options));

        /// <inheritdoc />
        public Task AbortCherryPickAsync(CancellationToken cancellationToken = default) =>
            _worktree.AbortCherryPickAsync(cancellationToken);

        /// <inheritdoc />
        public void AbortCherryPick() => SyncRunner.Run(() => AbortCherryPickAsync());

        /// <inheritdoc />
        public Task ContinueCherryPickAsync(CancellationToken cancellationToken = default) =>
            _worktree.ContinueCherryPickAsync(cancellationToken);

        /// <inheritdoc />
        public void ContinueCherryPick() => SyncRunner.Run(() => ContinueCherryPickAsync());

        /// <inheritdoc />
        public Task<MergeResult> RevertAsync(
            string committish,
            Signature? committer = null,
            RevertOptions? options = null,
            CancellationToken cancellationToken = default) =>
            _worktree.RevertAsync(committish, committer, options, cancellationToken);

        /// <inheritdoc />
        public MergeResult Revert(string committish, Signature? committer = null, RevertOptions? options = null) =>
            SyncRunner.Run(() => RevertAsync(committish, committer, options));

        /// <inheritdoc />
        public Task AbortRevertAsync(CancellationToken cancellationToken = default) =>
            _worktree.AbortRevertAsync(cancellationToken);

        /// <inheritdoc />
        public void AbortRevert() => SyncRunner.Run(() => AbortRevertAsync());

        /// <inheritdoc />
        public Task ContinueRevertAsync(CancellationToken cancellationToken = default) =>
            _worktree.ContinueRevertAsync(cancellationToken);

        /// <inheritdoc />
        public void ContinueRevert() => SyncRunner.Run(() => ContinueRevertAsync());

        /// <inheritdoc />
        public Task<MergeResult> RebaseAsync(
            string upstream,
            RebaseOptions? options = null,
            CancellationToken cancellationToken = default) =>
            _worktree.RebaseAsync(upstream, options, cancellationToken);

        /// <inheritdoc />
        public MergeResult Rebase(string upstream, RebaseOptions? options = null) =>
            SyncRunner.Run(() => RebaseAsync(upstream, options));

        /// <inheritdoc />
        public Task AbortRebaseAsync(CancellationToken cancellationToken = default) =>
            _worktree.AbortRebaseAsync(cancellationToken);

        /// <inheritdoc />
        public void AbortRebase() => SyncRunner.Run(() => AbortRebaseAsync());

        /// <inheritdoc />
        public Task ContinueRebaseAsync(CancellationToken cancellationToken = default) =>
            _worktree.ContinueRebaseAsync(cancellationToken);

        /// <inheritdoc />
        public void ContinueRebase() => SyncRunner.Run(() => ContinueRebaseAsync());

        /// <inheritdoc />
        public Task<IReadOnlyList<BlameLine>> BlameAsync(
            string filePath,
            BlameOptions? options = null,
            CancellationToken cancellationToken = default) =>
            _worktree.BlameAsync(filePath, options, cancellationToken);

        /// <inheritdoc />
        public IReadOnlyList<BlameLine> Blame(string filePath, BlameOptions? options = null) =>
            SyncRunner.Run(() => BlameAsync(filePath, options));

        /// <inheritdoc />
        public Task ResetAsync(
            ResetMode resetMode,
            string? committish = null,
            CancellationToken cancellationToken = default) =>
            _worktree.ResetAsync(resetMode, committish, cancellationToken);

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
            using var lease = await _context.LockAsync(true, cancellationToken).ConfigureAwait(false);
            return await lease.Context.RunAsync(
                arguments,
                throwOnNonZeroExitCode: throwOnNonZeroExitCode,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public GitCommandResult ExecuteRaw(IReadOnlyList<string> arguments, bool throwOnNonZeroExitCode = true) =>
            SyncRunner.Run(() => ExecuteRawAsync(arguments, throwOnNonZeroExitCode));

        #endregion

        private static string ResolveRelativePath(string baseDir, string path)
        {
            return Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(Path.Combine(baseDir, path));
        }

        internal static IGitCommandExecutor CreateExecutor(GitRepositoryOptions? options)
        {
            return options?.CommandExecutor ??
                   new CliWrapGitCommandExecutor(options?.GitExecutablePath, options?.DefaultTimeout, options?.CommandTracer);
        }
    }
}
