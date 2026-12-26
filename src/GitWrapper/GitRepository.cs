using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Operations;
using GitWrapper.Options;

namespace GitWrapper
{
    /// <summary>
    /// Entry point for interacting with a Git repository via the Git CLI (powered by CliWrap).
    /// Designed as an async-first (with sync wrappers) replacement for LibGit2Sharp.Repository.
    /// </summary>
    public sealed class GitRepository : IGitRepository
    {
        private static readonly string[] RevParseGitDirArgs = { "rev-parse", "--git-dir" };
        private static readonly string[] RevParseRepoInfoArgs = { "rev-parse", "--git-dir", "--is-bare-repository" };
        private static readonly string[] RevParseTopLevelArgs = { "rev-parse", "--show-toplevel" };
        private static readonly string[] RevParseVerifyHeadArgs = { "rev-parse", "--verify", "HEAD" };
        private static readonly string[] SymbolicRefHeadArgs = { "symbolic-ref", "-q", "HEAD" };
        private static readonly string[] MergeAbortArgs = { "merge", "--abort" };
        private static readonly char[] LineSeparators = { '\r', '\n' };

        private readonly GitRepositoryContext _context;

        public string WorkingDirectory => _context.WorkingDirectory;

        public IndexOperations Index { get; }

        public CommitOperations Commits { get; }

        public BranchOperations Branches { get; }

        public TagOperations Tags { get; }

        public DiffOperations Diff { get; }

        public StashOperations Stashes { get; }

        public RemoteOperations Remotes { get; }

        public NetworkOperations Network { get; }

        public ConfigOperations Config { get; }

        public GitRepository(string repositoryPath, GitRepositoryOptions? options = null)
        {
            if (string.IsNullOrWhiteSpace(repositoryPath))
            {
                throw new ArgumentException("Repository path cannot be empty.", nameof(repositoryPath));
            }

            var fullPath = Path.GetFullPath(repositoryPath);
            if (!Directory.Exists(fullPath))
            {
                throw new DirectoryNotFoundException($"Repository directory does not exist: '{fullPath}'.");
            }

            options ??= new GitRepositoryOptions();
            var executor = options.CommandExecutor ??
                           new CliWrapGitCommandExecutor(options.GitExecutablePath, options.DefaultTimeout);

            _context = new GitRepositoryContext(fullPath, executor, options.DefaultCredentials);

            Index = new IndexOperations(_context);
            Commits = new CommitOperations(_context);
            Branches = new BranchOperations(_context);
            Tags = new TagOperations(_context);
            Diff = new DiffOperations(_context);
            Stashes = new StashOperations(_context);
            Remotes = new RemoteOperations(_context);
            Network = new NetworkOperations(_context, Remotes);
            Config = new ConfigOperations(_context);
        }

        #region Static Factory & Discovery Methods

        public static async Task<GitRepository> InitAsync(
            string path,
            InitOptions? initOptions = null,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Path cannot be empty.", nameof(path));
            }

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

            var executor = CreateExecutor(repositoryOptions);
            await executor.ExecuteAsync(new GitCommandRequest(args), cancellationToken).ConfigureAwait(false);

            return new GitRepository(fullPath, repositoryOptions);
        }

        public static GitRepository Init(
            string path,
            InitOptions? initOptions = null,
            GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => InitAsync(path, initOptions, repositoryOptions));

        public static async Task<GitRepository> CloneAsync(
            string sourceUrl,
            string workdirPath,
            CloneOptions? cloneOptions = null,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sourceUrl))
            {
                throw new ArgumentException("Source URL cannot be empty.", nameof(sourceUrl));
            }

            if (string.IsNullOrWhiteSpace(workdirPath))
            {
                throw new ArgumentException("Working directory path cannot be empty.", nameof(workdirPath));
            }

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

            args.Add("--");
            args.Add(sourceUrl);
            args.Add(fullPath);

            var executor = CreateExecutor(repositoryOptions);
            var credentials = cloneOptions.Credentials ?? repositoryOptions?.DefaultCredentials;

            await executor.ExecuteAsync(
                new GitCommandRequest(args, credentials: credentials),
                cancellationToken).ConfigureAwait(false);

            return new GitRepository(fullPath, repositoryOptions);
        }

        public static GitRepository Clone(
            string sourceUrl,
            string workdirPath,
            CloneOptions? cloneOptions = null,
            GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => CloneAsync(sourceUrl, workdirPath, cloneOptions, repositoryOptions));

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

            var executor = CreateExecutor(repositoryOptions);
            var result = await executor.ExecuteAsync(
                new GitCommandRequest(RevParseGitDirArgs, fullPath, throwOnNonZeroExitCode: false),
                cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                return null;
            }

            var gitDir = result.StandardOutput.Trim();
            if (string.IsNullOrEmpty(gitDir))
            {
                return null;
            }

            return Path.IsPathRooted(gitDir)
                ? Path.GetFullPath(gitDir)
                : Path.GetFullPath(Path.Combine(fullPath, gitDir));
        }

        public static string? Discover(string startingPath, GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => DiscoverAsync(startingPath, repositoryOptions));

        public static async Task<bool> IsValidAsync(
            string path,
            GitRepositoryOptions? repositoryOptions = null,
            CancellationToken cancellationToken = default)
        {
            var discovered = await DiscoverAsync(path, repositoryOptions, cancellationToken).ConfigureAwait(false);
            return discovered != null;
        }

        public static bool IsValid(string path, GitRepositoryOptions? repositoryOptions = null) =>
            SyncRunner.Run(() => IsValidAsync(path, repositoryOptions));

        #endregion

        #region Repository Info & Head

        public async Task<RepositoryInformation> GetInfoAsync(CancellationToken cancellationToken = default)
        {
            var infoRes = await _context.RunAsync(
                RevParseRepoInfoArgs,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var infoLines = infoRes.StandardOutput.Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            var gitDirRaw = infoLines.Length > 0 ? infoLines[0].Trim() : ".git";
            var gitDir = Path.IsPathRooted(gitDirRaw)
                ? Path.GetFullPath(gitDirRaw)
                : Path.GetFullPath(Path.Combine(WorkingDirectory, gitDirRaw));

            var isBare = infoLines.Length > 1 &&
                         string.Equals(infoLines[1].Trim(), "true", StringComparison.OrdinalIgnoreCase);

            string? workDir = null;
            if (!isBare)
            {
                var topLevelRes = await _context.RunAsync(
                    RevParseTopLevelArgs,
                    throwOnNonZeroExitCode: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (topLevelRes.IsSuccess && !string.IsNullOrWhiteSpace(topLevelRes.StandardOutput))
                {
                    workDir = Path.GetFullPath(topLevelRes.StandardOutput.Trim());
                }
            }

            var headVerifyRes = await _context.RunAsync(
                RevParseVerifyHeadArgs,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            var isHeadUnborn = !headVerifyRes.IsSuccess;

            var isHeadDetached = false;
            if (!isHeadUnborn)
            {
                var symRefRes = await _context.RunAsync(
                    SymbolicRefHeadArgs,
                    throwOnNonZeroExitCode: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                isHeadDetached = !symRefRes.IsSuccess;
            }

            return new RepositoryInformation(gitDir, workDir, isBare, isHeadDetached, isHeadUnborn);
        }

        public RepositoryInformation GetInfo() => SyncRunner.Run(() => GetInfoAsync());

        public async Task<Branch?> GetHeadAsync(CancellationToken cancellationToken = default)
        {
            var branches = await Branches.ListAsync(includeRemote: false, cancellationToken).ConfigureAwait(false);
            var current = branches.FirstOrDefault(b => b.IsCurrentRepositoryHead);
            if (current != null)
            {
                return current;
            }

            // Detached HEAD fallback
            var headCommit = await Commits.LookupAsync("HEAD", cancellationToken).ConfigureAwait(false);
            if (headCommit != null)
            {
                return new Branch("(no branch)", "HEAD", headCommit.Id, isRemote: false, isCurrentRepositoryHead: true);
            }

            return null;
        }

        public Branch? GetHead() => SyncRunner.Run(() => GetHeadAsync());

        #endregion

        #region Convenience Shortcuts (LibGit2Sharp-style)

        public Task<RepositoryStatus> RetrieveStatusAsync(StatusOptions? options = null, CancellationToken cancellationToken = default) =>
            Index.RetrieveStatusAsync(options, cancellationToken);

        public RepositoryStatus RetrieveStatus(StatusOptions? options = null) =>
            Index.RetrieveStatus(options);

        public Task StageAsync(string path, StageOptions? options = null, CancellationToken cancellationToken = default) =>
            Index.StageAsync(path, options, cancellationToken);

        public void Stage(string path, StageOptions? options = null) =>
            Index.Stage(path, options);

        public Task StageAsync(IEnumerable<string> paths, StageOptions? options = null, CancellationToken cancellationToken = default) =>
            Index.StageAsync(paths, options, cancellationToken);

        public void Stage(IEnumerable<string> paths, StageOptions? options = null) =>
            Index.Stage(paths, options);

        public Task StageAllAsync(CancellationToken cancellationToken = default) =>
            Index.StageAllAsync(cancellationToken);

        public void StageAll() => Index.StageAll();

        public Task UnstageAsync(string path, CancellationToken cancellationToken = default) =>
            Index.UnstageAsync(path, cancellationToken);

        public void Unstage(string path) => Index.Unstage(path);

        public Task UnstageAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default) =>
            Index.UnstageAsync(paths, cancellationToken);

        public void Unstage(IEnumerable<string> paths) => Index.Unstage(paths);

        public Task<Commit> CommitAsync(
            string message,
            Signature? author = null,
            Signature? committer = null,
            CommitOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Commits.CommitAsync(message, author, committer, options, cancellationToken);

        public Commit Commit(
            string message,
            Signature? author = null,
            Signature? committer = null,
            CommitOptions? options = null) =>
            Commits.Commit(message, author, committer, options);

        public Task CheckoutAsync(
            string branchOrCommit,
            CheckoutOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(branchOrCommit))
            {
                throw new ArgumentException("Target branch or commit cannot be empty.", nameof(branchOrCommit));
            }

            options ??= new CheckoutOptions();
            var args = new List<string> { "checkout" };

            if (options.Force)
            {
                args.Add("--force");
            }

            if (options.CreateBranch)
            {
                args.Add("-b");
                args.Add(branchOrCommit);
                if (!string.IsNullOrWhiteSpace(options.StartPoint))
                {
                    args.Add(options.StartPoint!);
                }
            }
            else
            {
                args.Add(branchOrCommit);
            }

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        public void Checkout(string branchOrCommit, CheckoutOptions? options = null) =>
            SyncRunner.Run(() => CheckoutAsync(branchOrCommit, options));

        public Task CheckoutPathsAsync(
            string committishOrBranchSpec,
            IEnumerable<string> paths,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(committishOrBranchSpec))
            {
                throw new ArgumentException("Committish cannot be empty.", nameof(committishOrBranchSpec));
            }

            if (paths == null)
            {
                throw new ArgumentNullException(nameof(paths));
            }

            var pathList = paths.ToList();
            if (pathList.Count == 0)
            {
                return Task.CompletedTask;
            }

            var args = new List<string> { "checkout", committishOrBranchSpec, "--" };
            args.AddRange(pathList);
            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        public void CheckoutPaths(string committishOrBranchSpec, IEnumerable<string> paths) =>
            SyncRunner.Run(() => CheckoutPathsAsync(committishOrBranchSpec, paths));

        public async Task<MergeResult> MergeAsync(
            string branchOrCommit,
            Signature? merger = null,
            MergeOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(branchOrCommit))
            {
                throw new ArgumentException("Branch or commit cannot be empty.", nameof(branchOrCommit));
            }

            options ??= new MergeOptions();
            var args = new List<string> { "merge" };

            switch (options.FastForwardStrategy)
            {
                case FastForwardStrategy.FastForwardOnly:
                    args.Add("--ff-only");
                    break;
                case FastForwardStrategy.NoFastForward:
                    args.Add("--no-ff");
                    break;
            }

            if (!options.CommitOnSuccess)
            {
                args.Add("--no-commit");
            }

            if (options.Squash)
            {
                args.Add("--squash");
            }

            if (!string.IsNullOrWhiteSpace(options.Message))
            {
                args.Add("-m");
                args.Add(options.Message!);
            }

            args.Add(branchOrCommit);

            var env = GitRepositoryContext.BuildSignatureEnv(merger, merger);

            var result = await _context.RunAsync(
                args,
                environmentVariables: env.Count > 0 ? env : null,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await Network.InterpretMergeOrPullResultAsync(result, args, cancellationToken).ConfigureAwait(false);
        }

        public MergeResult Merge(string branchOrCommit, Signature? merger = null, MergeOptions? options = null) =>
            SyncRunner.Run(() => MergeAsync(branchOrCommit, merger, options));

        public Task AbortMergeAsync(CancellationToken cancellationToken = default) =>
            _context.RunAsync(MergeAbortArgs, cancellationToken: cancellationToken);

        public void AbortMerge() => SyncRunner.Run(() => AbortMergeAsync());

        public Task ResetAsync(
            ResetMode resetMode,
            string? committish = null,
            CancellationToken cancellationToken = default)
        {
            var modeFlag = resetMode switch
            {
                ResetMode.Soft => "--soft",
                ResetMode.Mixed => "--mixed",
                ResetMode.Hard => "--hard",
                _ => throw new ArgumentOutOfRangeException(nameof(resetMode), resetMode, null)
            };

            var args = new List<string> { "reset", modeFlag };
            if (!string.IsNullOrWhiteSpace(committish))
            {
                args.Add(committish!);
            }

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        public void Reset(ResetMode resetMode, string? committish = null) =>
            SyncRunner.Run(() => ResetAsync(resetMode, committish));

        public Task<GitCommandResult> ExecuteRawAsync(
            IReadOnlyList<string> arguments,
            bool throwOnNonZeroExitCode = true,
            CancellationToken cancellationToken = default)
        {
            return _context.RunAsync(
                arguments,
                throwOnNonZeroExitCode: throwOnNonZeroExitCode,
                cancellationToken: cancellationToken);
        }

        public GitCommandResult ExecuteRaw(IReadOnlyList<string> arguments, bool throwOnNonZeroExitCode = true) =>
            SyncRunner.Run(() => ExecuteRawAsync(arguments, throwOnNonZeroExitCode));

        #endregion

        private static IGitCommandExecutor CreateExecutor(GitRepositoryOptions? options)
        {
            return options?.CommandExecutor ??
                   new CliWrapGitCommandExecutor(options?.GitExecutablePath, options?.DefaultTimeout);
        }
    }
}
