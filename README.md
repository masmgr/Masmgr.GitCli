# GitWrapper

A `.NET Standard 2.0` / `.NET Framework 4.8` compatible C# wrapper around the Git CLI, powered by [CliWrap](https://github.com/Tyrrrz/CliWrap) and designed as a practical replacement for **LibGit2Sharp**.

## Key Features

- **Broad Target Compatibility**: Multi-targets `netstandard2.0` and `net10.0` (LTS) so it runs seamlessly on `.NET Framework 4.8` as well as `.NET 10+`.
- **Async-First with Safe Sync Wrappers**: Every operation provides an `*Async(..., CancellationToken)` method alongside a synchronous counterpart executed through a deadlock-safe runner (`SynchronizationContext`-aware for WPF / WinForms / ASP.NET Classic).
- **LibGit2Sharp-Inspired API**: Familiar domain models (`Commit`, `Branch`, `Tag`, `Signature`, `ObjectId`, `RepositoryStatus`, `FileStatus`, `MergeResult`, `PatchStats`) and repository facades.
- **High-Performance Diff & Batch Blob Reading**:
  - Opt-out rename detection (`RenameDetectionMode.Disabled` → `--no-renames`) and lightweight diff modes (`CompareFileChangesAsync`, `CompareFileNamesAsync`).
  - Single-process batch file retrieval via `git cat-file --batch` (`Objects.ReadFilesBatchAsync`) with binary-safe raw `byte[]` streaming, direct `Stream` piping (`Objects.CopyFileToStreamAsync`), and lazy `IAsyncEnumerable<Commit>` log streaming (`Commits.StreamAsync`).
- **Repository Maintenance**: Built-in support for `count-objects`, `gc`, `prune`, `repack`, `fsck`, `clean`, and `commit-graph write`.
- **Advanced Git Operations**: Supports `blame`, `cherry-pick`, `revert`, `rebase`, `archive` export (ZIP/TAR), `submodule`, and linked `worktree` management.
- **Observability & Progress**: Real-time `IProgress<GitProgress>` callbacks for long-running commands (`clone`, `fetch`, `push`, `gc`) and sanitized `GitCommandTrace` hooks (`GitRepositoryOptions.CommandTracer`).
- **Secure Credential Handling**: HTTPS authentication via temporary `GIT_ASKPASS` helper scripts (reading secrets from child-process environment variables rather than disk or command-line arguments), SSH authentication via `GIT_SSH_COMMAND` with single-quote escaping, and automatic URL credential masking in exceptions.
- **Robust Output Parsing**: Uses machine-readable Git flags (`--porcelain=v2 -z`, `for-each-ref`, `--list --null`, `core.quotepath=false`, `LC_ALL=C`, `GIT_TERMINAL_PROMPT=0`) to handle Unicode/Japanese paths, spaces, renames, and multiline commit messages reliably.

## Requirements

- **Git CLI**: Git **2.23+** available on `PATH` (or explicitly configured via `GitRepositoryOptions.GitExecutablePath`).
  - `Maintenance.WriteCommitGraphAsync()` (`--changed-paths`) requires **Git 2.27+**.
  - `InitOptions.InitialBranchName` (`--initial-branch`) requires **Git 2.28+**. Omit this option on older versions.
  - `RepackOptions.Geometric` (`--geometric=2`) requires **Git 2.31+**.
- **Runtime**: `.NET 10+` (LTS) or `.NET Framework 4.8+` (via `netstandard2.0`).

## Quick Start

### Open an existing repository

```csharp
using System;
using System.Linq;
using GitWrapper;
using GitWrapper.Options;

var repo = await GitRepository.OpenFromAsync(Environment.CurrentDirectory);
var status = await repo.RetrieveStatusAsync();
Console.WriteLine($"{repo.WorkingDirectory} on {status.BranchName}");

// Paths from status and diff are relative to the worktree root, even when
// the application starts in a subdirectory. Review the selection before staging.
var modified = status.Modified.Select(entry => entry.FilePath).ToArray();
foreach (var path in modified)
{
    Console.WriteLine(path);
}
// await repo.StageAsync(modified);
```

To include ignored files while hiding untracked files, use
`new StatusOptions { IncludeIgnored = true, IncludeUntracked = false }`.
Tracked changes remain visible. GitWrapper requests both kinds of files from Git
and filters out untracked entries, so large untracked directories can add work.

### Basic Repository Workflow

```csharp
using System;
using System.IO;
using System.Threading.Tasks;
using GitWrapper;
using GitWrapper.Models;
using GitWrapper.Options;

// Initialize a repository
var repo = await GitRepository.InitAsync(
    @"C:\work\my-repo",
    new InitOptions { InitialBranchName = "main" });

// Create a file, stage, and commit
File.WriteAllText(Path.Combine(repo.WorkingDirectory, "hello.txt"), "Hello, GitWrapper!\n");
await repo.StageAllAsync();
var author = new Signature("Alice", "alice@example.com", DateTimeOffset.Now);
var commit = await repo.CommitAsync("Initial commit", author, author);

// Inspect status (sync wrapper is also available and safe under UI SynchronizationContexts)
var status = repo.RetrieveStatus();
Console.WriteLine($"Dirty: {status.IsDirty}, Head: {commit.Id.ShortSha}");
```

### Fast Tag/Commit Diff & Batch File Content Retrieval

```csharp
using GitWrapper.Options;

// 1. Get only added/modified file names between two tags without rename detection overhead
var changedFiles = await repo.Diff.CompareFileNamesAsync("v1.0", "v2.0", new DiffOptions
{
    RenameDetection = RenameDetectionMode.Disabled,
    DiffFilter = "AM"
});

// 2. Read raw bytes of all changed files at v2.0 in a single `git cat-file --batch` process
var fileContents = await repo.Objects.ReadFilesBatchAsync("v2.0", changedFiles);
foreach (var kvp in fileContents)
{
    if (kvp.Value != null)
    {
        Console.WriteLine($"{kvp.Key}: {kvp.Value.Length} bytes");
    }
}
```

### Raw diffs and blob IDs

For regular files, use a raw diff and a single batch process to read changed content.
Keep the entries when multiple paths may reference the same blob.

```csharp
using System.Linq;
using GitWrapper.Options;

var changes = await repo.Diff.CompareRawAsync("v1.0", "v2.0", new DiffOptions
{
    RenameDetection = RenameDetectionMode.Disabled,
    DiffFilter = "AM"
});
var ids = changes.Where(c => c.NewObjectId != null).Select(c => c.NewObjectId!);
await repo.Objects.ProcessBlobsAsync(ids, async (id, stream, token) =>
{
    if (stream != null)
    {
        await stream.CopyToAsync(destination, 32768, token);
    }
});
```

The example concatenates the bytes into a caller-provided `destination` stream.
Raw diffs leave line counts and binary detection unset. An absent side or an
unhashed working-tree file has a null ID. Gitlinks refer to commits. Only
pass blob IDs to the read APIs. A present non-blob or mismatched ID fails the batch.

| API | Payload lifetime |
| --- | --- |
| `ReadBlobsBatchAsync` | The dictionary retains all byte arrays. |
| `StreamBlobsAsync` | Each iteration yields a key and one independent byte array. |
| `ProcessBlobsAsync` | The read-only stream expires when the callback completes. Unread bytes are skipped. |

Each distinct ID is requested once, in first-seen order. Missing objects yield
null and empty blobs yield zero bytes. The synchronous versions omit `Async`.
The default executor streams directly from Git. Custom executors fall back to
`ExecuteBinaryAsync` and buffer stdout. Timeouts include callback and iteration
time. Observe the callback token and await all reads before returning. An
exception stops processing, and earlier callbacks may already have run.
Prefer a 64-bit host for large batches. On .NET Framework console hosts with
a UTF-8 BOM on redirected stdin, set `Console.InputEncoding = new System.Text.UTF8Encoding(false)`
at application startup to keep the first Git request intact.

Use `repo.Commits.QuerySummariesAsync(new LogOptions { MaxCount = 500 })`
to fetch only IDs, subjects, author names and dates. Load details on demand
with `repo.Commits.LookupAsync(summary.Id.Sha)`.

### Repository Maintenance

`repo.Maintenance.GetGitVersionAsync()` returns a numeric version without
vendor suffixes. Check it before using version-dependent operations such as
`RunAutoAsync()` (Git 2.30+). `WriteMultiPackIndexAsync()` indexes existing packs.

```csharp
using GitWrapper.Options;

var storage = await repo.Maintenance.CountObjectsAsync();
if (storage.LooseObjectCount > 1000)
{
    await repo.Maintenance.GcAsync(new GcOptions { Auto = true });
    await repo.Maintenance.WriteCommitGraphAsync();
}

var fsck = await repo.Maintenance.FsckAsync(new FsckOptions { Full = true });
if (!fsck.IsHealthy)
{
    Console.WriteLine(string.Join(Environment.NewLine, fsck.Findings));
}
```

### Authentication

```csharp
using GitWrapper.Credentials;
using GitWrapper.Options;

// HTTPS (PAT / username & password) via temporary GIT_ASKPASS scope
var httpsCreds = new UsernamePasswordCredentials("x-access-token", personalAccessToken);
await GitRepository.CloneAsync(
    "https://github.com/org/repo.git",
    @"C:\work\repo",
    new CloneOptions { Credentials = httpsCreds });

// SSH private key via GIT_SSH_COMMAND
var sshCreds = new SshKeyCredentials(@"C:\Users\alice\.ssh\id_ed25519");
await repo.Network.FetchAsync("origin", new FetchOptions { Credentials = sshCreds });
```

## LibGit2Sharp Migration Mapping

| LibGit2Sharp | GitWrapper (Async / Sync) |
| :--- | :--- |
| `Repository.Init(path)` | `GitRepository.InitAsync(path)` / `Init(path)` |
| `Repository.Clone(url, path, opts)` | `GitRepository.CloneAsync(url, path, opts)` / `Clone(...)` |
| `Repository.Discover(path)` | `GitRepository.DiscoverAsync(path)` / `Discover(path)` |
| `Repository.IsValid(path)` | `GitRepository.IsValidAsync(path)` / `IsValid(path)` |
| `repo.RetrieveStatus(opts)` | `repo.RetrieveStatusAsync(opts)` / `RetrieveStatus(opts)` |
| `Commands.Stage` / `Unstage` / `Remove` / `Move` | `repo.StageAsync` / `UnstageAsync` / `Index.RemoveAsync` / `Index.MoveAsync` |
| `repo.Commit(msg, author, committer)` | `repo.CommitAsync(msg, author, committer, opts)` |
| `repo.Commits.QueryBy(filter)` / `Lookup` | `repo.Commits.QueryByAsync(opts)` / `StreamAsync(opts)` / `LookupAsync(rev)` / `ResolveIdAsync(rev)` |
| `repo.Branches` / `CreateBranch` | `repo.Branches.ListAsync()` / `AddAsync()` / `RenameAsync()` / `RemoveAsync()` / `SetUpstreamAsync()` |
| `Commands.Checkout` | `repo.CheckoutAsync(...)` / `CheckoutPathsAsync(...)` |
| `repo.Diff.Compare<Patch>(...)` | `repo.Diff.CompareAsync(...)` / `CompareFileChangesAsync(...)` / `CompareFileNamesAsync(...)` / `ComparePatchAsync(...)` |
| `repo.Merge(...)` / `repo.Reset(...)` | `repo.MergeAsync(...)` / `AbortMergeAsync()` / `ResetAsync(...)` |
| `repo.Tags` / `ApplyTag` | `repo.Tags.ListAsync()` / `GetAsync()` / `AddAsync()` / `AddAnnotatedAsync()` / `RemoveAsync()` |
| `repo.Stashes` | `repo.Stashes.ListAsync()` / `AddAsync()` / `ApplyAsync()` / `PopAsync()` / `RemoveAsync()` / `ClearAsync()` |
| `repo.Network.Remotes` / `Fetch` / `Pull` / `Push` | `repo.Remotes.*` / `repo.Network.FetchAsync()` / `PullAsync()` / `PushAsync()` / `ListReferencesAsync()` |
| `repo.Config` | `repo.Config.GetAsync()` / `SetAsync()` / `UnsetAsync()` / `ListAsync()` |
| `commit[path].Target as Blob` | `repo.Objects.ReadFileBytesAsync()` / `CopyFileToStreamAsync()` / `ReadFileTextAsync()` / `ReadFilesBatchAsync()` / `ListTreeAsync()` / `ExportArchiveAsync()` |
| `repo.Blame(...)` / `CherryPick` / `Revert` / `Rebase` | `repo.BlameAsync()` / `CherryPickAsync()` / `RevertAsync()` / `RebaseAsync()` (with `Abort*` / `Continue*`) |
| `repo.Submodules` / `repo.Worktrees` | `repo.Submodules.ListAsync()` / `UpdateAsync()` / `SyncAsync()`, `repo.Worktrees.ListAsync()` / `AddAsync()` / `RemoveAsync()` / `PruneAsync()` |
| *(CLI Maintenance)* | `repo.Maintenance.CountObjectsAsync()` / `GcAsync()` / `PruneAsync()` / `RepackAsync()` / `FsckAsync()` / `CleanAsync()` / `WriteCommitGraphAsync()` |

### Choosing a repository path

| Method | Behavior |
| :--- | :--- |
| `IsValid(path)` | Checks the specified worktree root, Git directory or bare repository. A nested source directory returns `false`. |
| `IsInsideRepository(path)` | Searches from an existing file or directory, including parent directories. Use this to retain the former `IsValid` behavior. |
| `Discover(path)` | Returns the Git administration directory or `null`. You can pass the result to `new GitRepository(gitDir)` for a regular repository, linked worktree or bare repository. |
| `OpenFrom(path)` | Finds and opens the enclosing repository from a file or directory. Throws `RepositoryNotFoundException` if discovery fails. |

Each method has an async counterpart. The constructor accepts an existing directory and defers Git validation until command execution.
When opening a subdirectory, `WorkingDirectory` and command execution now use the worktree root.
Pass root-relative paths to file operations. This also affects relative arguments to `ExecuteRaw`.
For a bare repository, `WorkingDirectory` is the bare repository directory and worktree operations remain unavailable.

### Handling missing commits and failures

`repo.Commits.Lookup(revision)` and `repo.Commits.ResolveId(revision)` return `null` for a missing commit, including an unborn HEAD.
Git command failures such as running outside a repository now propagate as `GitException` subclasses.
Catch `RepositoryNotFoundException` separately when the application can prompt for another directory.

### Handling merge results

```csharp
var result = await repo.MergeAsync("feature", options: new MergeOptions { Squash = true });
if (result.HasConflicts)
{
    Console.WriteLine(string.Join(Environment.NewLine, result.ConflictedFiles));
}
else if (result.RequiresCommit)
{
    Console.WriteLine("Review the staged changes before committing.");
}
else
{
    Console.WriteLine($"{result.Status}: {result.PreviousHeadId} -> {result.ResultingHeadId}");
}
```

Update switches over `MergeStatus` to handle three additional outcomes:

| Status | Meaning |
| :--- | :--- |
| `PendingCommit` | A squash, a merge stopped before committing, or a no-commit cherry-pick or revert left work to commit. |
| `Committed` | A cherry-pick or revert created a commit. |
| `Rebased` | A rebase changed HEAD. |

A fast-forward can still advance HEAD with `CommitOnSuccess = false`. Set
`FastForwardStrategy = FastForwardStrategy.NoFastForward` to stop before creating a merge commit.
`CommitId` remains the resulting HEAD on success, including the unchanged HEAD for a pending commit.
On conflicts, `CommitId` is null and `ResultingHeadId` reports HEAD at the stop point when available.

## Building, Testing, and Coverage

```powershell
# Build (enforces analyzers, code style, complexity metrics, and XML documentation)
dotnet build GitWrapper.sln -c Release

# Run unit, FsCheck property-based, and Git CLI integration tests
dotnet test GitWrapper.sln -c Release

# Collect Cobertura code coverage
dotnet test GitWrapper.sln --collect:"XPlat Code Coverage" --settings coverlet.runsettings --results-directory TestResults
```

## Benchmarks

Run from the repository root. The arguments select the number of files and
commits. Use `net10.0` for the modern runtime.

```powershell
dotnet run -c Release -f net48 --project benchmarks/GitWrapper.Benchmarks -- 1000 1000
dotnet run -c Release -f net48 --project benchmarks/GitWrapper.Benchmarks -- 5000 50000
```

The harness imports a temporary repository with distinct eight-byte files and
renames every file in the last commit. It checks counts and byte totals, warms
each scenario once and reports one timed run. Repeat runs on representative
data before drawing conclusions. A relative elapsed time of 100 equals the
corresponding LibGit2Sharp baseline. Command counts cover top-level Git calls.

Where Windows job accounting is available, CPU time and I/O byte deltas include
child processes. I/O includes pipes and cached operations, so use disk tracing
for physical disk traffic. Job peak committed memory is cumulative across the
run. It cannot isolate an individual scenario's peak.
