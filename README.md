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

## Installation

Install the [Git CLI](https://git-scm.com/downloads) on each machine that runs the application.
On Windows, install Git for Windows and restart the terminal or application so it picks up the new `PATH`.
Run `git --version` under the account that will run your app. The library does not bundle Git.

Run the commands below from the repository root with the .NET SDK. Replace
`../MyApp/MyApp.csproj` with your application's project file. Choose one installation method.

**Project reference** works directly from this checkout.

```powershell
dotnet add ../MyApp/MyApp.csproj reference ./src/GitWrapper/GitWrapper.csproj
```

**Local NuGet package** lets another project consume a build from this checkout.
Keep your normal NuGet sources enabled for dependencies. Use a fresh version for
each local build to avoid reusing a cached package.

```powershell
dotnet pack ./src/GitWrapper/GitWrapper.csproj -c Release -p:PackageVersion=0.0.0-local.1 -o ./src/GitWrapper/bin/local-feed
dotnet add ../MyApp/MyApp.csproj package GitWrapper --version 0.0.0-local.1 --no-restore
dotnet restore ../MyApp/MyApp.csproj -p:RestoreAdditionalProjectSources="$((Resolve-Path ./src/GitWrapper/bin/local-feed).Path)"
```

For repeatable builds, add the local feed to your solution's NuGet sources.
For .NET Framework 4.8, use the package's `netstandard2.0` build. In Visual Studio,
select the local feed in Manage NuGet Packages, enable prerelease versions and install
the version you packed. The examples use modern C# syntax. You can use the synchronous
methods inside existing .NET Framework applications.

### Check Git before opening a repository

```csharp
using System;
using GitWrapper;
using GitWrapper.Options;
using GitWrapper.Exceptions;

var options = new GitRepositoryOptions
{
    // Uncomment to use an explicit executable instead of PATH.
    // GitExecutablePath = @"C:\Program Files\Git\cmd\git.exe",
    DefaultTimeout = TimeSpan.FromSeconds(10)
};

try
{
    var git = await GitEnvironment.GetInfoAsync(options);
    Console.WriteLine($"{git.ExecutablePath} ({git.Version})");
    if (!git.IsSupported)
    {
        Console.Error.WriteLine($"Install Git {GitEnvironment.MinimumSupportedVersion} or later.");
        return;
    }
}
catch (Exception ex) when (ex is GitException || ex is FormatException || ex is TimeoutException)
{
    Console.Error.WriteLine(ex.Message);
    return;
}
```

Pass the same options to `GitRepository.OpenFromAsync(path, options)` or
`new GitRepository(path, options)` to use the installation you checked.
An explicit executable path takes precedence. Otherwise the resolver checks `PATH`
and then the standard Git for Windows installation under Program Files.

| Question | API and behavior |
| --- | --- |
| Can Git report a version? | `GitEnvironment.IsAvailable()` returns false for a missing or failed executable, unrecognized output or timeout. An older Git can still be available. |
| Can I use the core operations? | `GitEnvironment.GetInfo().IsSupported` checks the minimum version. See [Requirements](#requirements) for feature-specific minimums. |
| Which Git was selected? | `GetInfo().ExecutablePath` is the absolute path. A custom executor can report a version without exposing a path, in which case the path is null. |
| Why did the probe fail? | `GetInfo()` throws `GitNotFoundException` for a missing executable or startup failure. Check the configured path and permissions. Other command errors, timeouts and invalid output also propagate. |

Each call runs one version probe. Call `GetInfoAsync` directly if you need details.
Both async methods propagate caller cancellation.

### Runnable samples

| Sample | What it does |
| --- | --- |
| [RepositoryInspector](samples/RepositoryInspector/Program.cs) | Checks Git without a repository. With a path, shows the branch, five recent commits and status. Handles bare repositories and initial branches with no commits. |
| [ReleaseReport](samples/ReleaseReport/Program.cs) | Compares two commits, branches or tags, reports per-file line counts and lists up to 20 commit summaries. |

```powershell
dotnet run --project samples/RepositoryInspector -f net10.0
dotnet run --project samples/RepositoryInspector -f net10.0 -- .
dotnet run --project samples/ReleaseReport -f net10.0 -- . HEAD~1 HEAD
```

Use a repository with at least two commits for the last command. Replace `.` with a file
or directory inside another repository. The inspector also accepts an executable path
after the repository path. Both samples support `-f net48` on Windows and leave files,
the staging area and history unchanged. Exit codes are 0 for success, 1 for an operation
failure and 2 for an incorrect number of arguments.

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

Ignored files are included by default, as in LibGit2Sharp. Ignored files alone do
not make `IsDirty` true. Set `IncludeIgnored = false` to skip them on large trees.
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

### Opening a project and refreshing a view

Use `TryOpenFrom` when a file picker or IDE may return a path outside a repository.
The synchronous form is `GitRepository.TryOpenFrom(path, out var repo)`.
The async form returns a nullable repository. Both propagate Git errors.

```csharp
using System;
using GitWrapper;
using GitWrapper.Options;

var options = new GitRepositoryOptions
{
    CommandTracer = trace => Console.WriteLine(
        $"{trace.Duration.TotalMilliseconds:F0} ms {trace.Command}")
};
var repo = await GitRepository.TryOpenFromAsync(path, options);
if (repo == null)
{
    return;
}

var snapshot = await repo.GetSnapshotAsync(new StatusOptions { IncludeIgnored = false });
Console.WriteLine(snapshot.Head?.FriendlyName);
Console.WriteLine(snapshot.DefaultSignature?.Email);
if (!snapshot.Info.IsBare)
{
    Console.WriteLine(snapshot.Status?.IsDirty);
}
```

For an open worktree with a local branch and a commit, `GetSnapshot()` runs four Git
commands. Separate calls to `GetInfo()`, `GetHead()`, `GetDefaultSignature()` and
`RetrieveStatus()` run six in total (2 + 2 + 1 + 1). The snapshot reuses the branch
headers from status. On a bare repository it reads HEAD separately and returns null
for `Status`. Each refresh reads fresh data. External changes can occur between commands.

To test application code without launching Git, inject `IRepositorySnapshotProvider`
or a focused interface from `GitWrapper.Operations`. Pass the corresponding facade
directly, for example `LoadHistory(repo.Commits)`.

```csharp
static System.Collections.Generic.IReadOnlyList<GitWrapper.Models.Commit> LoadHistory(
    GitWrapper.Operations.ICommitOperations commits) => commits.GetRecent(10);
```

`IBranchOperations`, `IDiffOperations`, `IIndexOperations` and `INetworkOperations`
also expose subsets of the concrete APIs. Existing `IGitRepository` implementations
keep their original property types.

### Branches, commits and file history

Import `GitWrapper` to enable the extension methods on both `GitRepository` and
`IGitRepository`. Existing string overloads still accept revision expressions such as
`HEAD~2`. The examples below use an open repository named `repo`.

```csharp
using GitWrapper;
using GitWrapper.Options;

var branchName = await repo.GetCurrentBranchNameAsync();
var head = await repo.GetHeadCommitAsync();
var baseline = await repo.LookupCommitAsync("v1.0");
if (baseline != null && head != null)
{
    var changes = await repo.Diff.CompareAsync(baseline, head);
    var readme = await repo.Objects.ReadFileTextAsync(head.Id, "README.md");
    var commits = await repo.Commits.GetRangeAsync(baseline, head);
}

var latest = await repo.Commits.GetRecentAsync(10);
var history = await repo.Commits.GetFileHistoryAsync("src/Program.cs");
```

| HEAD state | `GetHead()` | `GetCurrentBranchName()` | `GetHeadCommit()` |
| :--- | :--- | :--- | :--- |
| Before the first commit | Named branch with a null `TipId` | Branch name | `null` |
| On a local branch | Current branch | Branch name | Current commit |
| Detached | Branch with canonical name `HEAD` | `null` | Checked-out commit |

**Migration change:** Before the first commit, check `repo.GetHead()?.TipId == null`
or `repo.GetInfo().IsHeadUnborn`. Earlier GitWrapper versions returned a null branch.

- `GetRecent(count)` passes the limit to Git. Zero returns no commits. Negative counts are invalid.
- `GetRange(from, to)` uses `from..to`, including commits reachable from `to` and excluding those reachable from `from`.
- `GetFileHistory(path)` treats the root-relative path literally and does not follow renames.

Pass a `Branch` to `Checkout` or `Merge` to use its current ref. Checking out a local
branch attaches HEAD. A remote-tracking branch or a commit produces a detached HEAD.
To create a new branch, call `repo.Branches.Add("topic", head)` with a non-null commit
and pass the returned branch to `repo.Checkout`.

`Commit`, `CommitSummary` and `ObjectId` implement `ICommitReference`. Use a commit ID
to pin a revision for checkout, merge, reset, cherry-pick, revert, branch or tag creation,
diffs, history ranges and file reads. Passing an object does not trigger another lookup.

### Staging paths and reading the configured identity

```csharp
using System;
using GitWrapper;

var signature = await repo.GetDefaultSignatureAsync();
if (signature != null)
{
    await repo.StageAsync("README.md", "src/Program.cs");
    await repo.CommitAsync("Update documentation and example", signature, signature);
}
```

`GetDefaultSignature()` uses the current local time. For a specific timestamp, use
`repo.Config.BuildSignature(when)`. Both read the effective `user.name` and `user.email`
and return `null` if either value is missing or blank.

`Stage`, `Unstage` and `Index.Remove` accept individual paths or multiple arguments.
Use the collection overloads for cancellation or staging options.
`repo.Index.Remove("old.txt")` also deletes the working file. Pass
`removeFromWorkingDirectory: false` to keep it on disk.

### Checking one file and staging patterns

```csharp
using GitWrapper;
using GitWrapper.Models;

var state = await repo.GetFileStatusAsync("src/a[1].cs");
if (state.HasFlag(FileStatus.ModifiedInWorkdir))
{
    repo.Stage("src/a[1].cs");
}

await repo.StageByPathSpecAsync(":(glob)src/**/*.cs");
await repo.UnstageByPathSpecAsync(":(glob)src/generated/**");
```

`GetFileStatus`, `Stage` and `Unstage` treat a file path literally. The status flags
combine index and worktree changes. A clean tracked file returns `Unaltered`, a missing
untracked path returns `Nonexistent`, and an ignored file returns `Ignored`. A path
filter can report a rename as a deletion or addition. Use `RetrieveStatus()` for
rename pairs or to inspect many files in one call.

Only pass intended Git patterns to the pathspec helpers. Git expands patterns such as
`*.cs` and interprets pathspec magic. The same helpers are available on `repo.Index`.

### Fast Tag/Commit Diff & Batch File Content Retrieval

```csharp
using GitWrapper.Options;

// 1. Get only added/modified file names between two tags without rename detection overhead
var changedFiles = await repo.Diff.CompareFileNamesAsync("v1.0", "v2.0", new DiffOptions
{
    RenameDetection = RenameDetectionMode.Disabled,
    ChangeKinds = DiffFilter.Added | DiffFilter.Modified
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

`ChangeKinds` accepts combinations of `DiffFilter` flags. The default `DiffFilter.None`
leaves all change types visible. For raw Git syntax such as lowercase exclusions,
use `new DiffOptions { DiffFilter = "d" }`. Combining a raw filter with nonzero flags
throws `ArgumentException`.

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

Start with the [migration guide](docs/libgit2sharp-migration.md) for behavior differences
and paired examples covering discovery, history, commits and reading file content.
Use the table below to locate individual operations.

| LibGit2Sharp | GitWrapper (Async / Sync) |
| :--- | :--- |
| `Repository.Init(path)` | `GitRepository.InitAsync(path)` / `Init(path)` |
| `Repository.Clone(url, path, opts)` | `GitRepository.CloneAsync(url, path, opts)` / `Clone(...)` |
| `Repository.Discover(path)` | `GitRepository.DiscoverAsync(path)` / `Discover(path)` |
| `Repository.IsValid(path)` | `GitRepository.IsValidAsync(path)` / `IsValid(path)` |
| `repo.Head.FriendlyName` / `repo.Head.Tip` | `repo.GetCurrentBranchName()` / `repo.GetHeadCommit()` |
| `repo.Lookup<Commit>(rev)` / `repo.Commits.Take(n)` | `repo.LookupCommit(rev)` / `repo.Commits.GetRecent(n)` |
| `repo.Config.BuildSignature(when)` | `repo.Config.BuildSignature(when)` / `repo.GetDefaultSignature()` for the current time |
| `repo.RetrieveStatus(opts)` | `repo.RetrieveStatusAsync(opts)` / `RetrieveStatus(opts)` |
| `repo.RetrieveStatus(path)` | `repo.GetFileStatus(path)` for one literal file |
| `Commands.Stage(repo, "*.cs")` | `repo.StageByPathSpec("*.cs")` |
| `repo.Network.Push(repo.Head)` | `repo.Network.PushCurrentBranch()` for a tracked branch |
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
| `OpenFrom(path)` | Finds and opens the enclosing repository from a file or directory. Throws `RepositoryNotFoundException` if no repository is found. |
| `TryOpenFrom(path, out var repo)` | Returns false for a missing path or repository. `TryOpenFromAsync(path)` returns null in these cases. |

Each method has an async counterpart. **The constructor now validates the exact directory.**
`new GitRepository(subdirectory)` throws `RepositoryNotFoundException` instead of opening
the parent repository. A missing directory throws `DirectoryNotFoundException`.
Use `GitRepository.OpenFrom(subdirectory)` when you intend to work on the enclosing
repository. This matters for operations such as `StageAll()` that affect the whole worktree.
Discovery and validation propagate Git failures such as malformed configuration.
Pass root-relative paths to file operations. This also affects relative arguments to `ExecuteRaw`.
For a bare repository, `WorkingDirectory` is the bare repository directory and worktree operations remain unavailable.

### Migrating status and commit handling

| Previously in GitWrapper | Current behavior |
| --- | --- |
| `status.Staged` included every indexed change. | `Staged` contains staged modifications to existing files. Use `AllStaged` for additions, modifications, deletions, renames and type changes together. |
| `RetrieveStatus()` omitted ignored entries. | Use `new StatusOptions { IncludeIgnored = false }` to retain the former behavior. |
| `Commit.Message` discarded trailing line breaks. | It preserves trailing newlines, including a missing final newline. Use `MessageShort` for a subject line. |
| A range could return a single commit from `LookupCommit`. | Use `repo.Commits.GetRange("v1", "v2")` for ranges. Single-commit lookups and ID resolution return null for `v1..v2`. |

```csharp
var status = await repo.RetrieveStatusAsync();
foreach (var entry in status.AllStaged)
{
    Console.WriteLine($"{entry.State} {entry.FilePath}");
}
```

### Selecting a remote and branch

For a branch with a configured upstream, use `repo.Network.PullCurrentBranch()`
and `repo.Network.PushCurrentBranch()`. Both use the tracked remote and branch,
even if the local name differs. `repo.Network.Push(branch)` uses the supplied local
branch's upstream. A missing upstream, detached HEAD or unborn current branch causes
the current-branch shortcuts to throw `InvalidOperationException` before transfer.

```csharp
// First publication to a same-named branch on origin, with tracking.
await repo.Network.PushCurrentBranchAsync("origin", new PushOptions { SetUpstream = true });

// Subsequent updates use the configured upstream.
await repo.Network.PullCurrentBranchAsync();
await repo.Network.PushCurrentBranchAsync();
await repo.Network.FetchAllAsync(new FetchOptions { Prune = true });
```

An explicit push remote always selects the same branch name as the local branch.
Use `Push(remoteName, refSpec)` for a different destination or a deletion.

```csharp
// Choose one pull mode.
await repo.Network.PullAsync();                  // configured upstream
// await repo.Network.PullAsync("origin", "topic"); // explicit source

// Fetch defaults to origin. Pass null explicitly for all remotes.
await repo.Network.FetchAsync(null, new FetchOptions { AllRemotes = true });
```

GitWrapper checks these combinations before starting Git and throws an
`ArgumentException` or a more specific argument exception for invalid input.

- **Pull** requires a remote when a branch is supplied. Replace `Pull(branchName: "topic")`
  with `Pull("origin", "topic")` after confirming the intended remote. Choose either
  rebase or fast-forward-only integration.
- **Fetch** requires a positive depth if supplied. Explicit refspecs require one remote.
  Do not combine `AllRemotes` with a remote name or refspecs.
- **Push** accepts either `Force` or `ForceWithLease`. With `Delete`, supply a single
  destination ref without a source, `PushTags` or `SetUpstream`.

### Handling missing commits and failures

`repo.Commits.Lookup(revision)` and `repo.Commits.ResolveId(revision)` return `null` for a missing commit, including an unborn HEAD.
Lookup resolves one commit ID before reading its details. Use `ResolveId` alone if
you only need the ID, or a history query to load many commits at once.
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

# Run unit, FsCheck property-based, Git CLI integration and compatibility tests
dotnet test GitWrapper.sln -c Release

# Compare both libraries on the same temporary repositories
dotnet test tests/GitWrapper.CompatibilityTests/GitWrapper.CompatibilityTests.csproj -c Release

# Collect Cobertura code coverage
dotnet test GitWrapper.sln --collect:"XPlat Code Coverage" --settings coverlet.runsettings --results-directory TestResults
```

The [compatibility suite](tests/GitWrapper.CompatibilityTests/RepositoryCompatibilityTests.cs)
compares GitWrapper with LibGit2Sharp 0.30.0 on .NET 10 and .NET Framework 4.8.
It covers repository discovery, snapshot metadata, single-file and aggregate status,
pathspec staging, upstream tracking, push and pull, renames, diffs, commit messages,
signatures, annotated tags, detached HEAD, binary content and conflicts.
The GitWrapper library and its NuGet package have no dependency on LibGit2Sharp.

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
