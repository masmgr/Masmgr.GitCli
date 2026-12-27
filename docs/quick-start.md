# Quick start

## Open an existing repository

```csharp
using System;
using System.Linq;
using Masmgr.GitCli;
using Masmgr.GitCli.Options;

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
Tracked changes remain visible. Masmgr.GitCli requests both kinds of files from Git
and filters out untracked entries, so large untracked directories can add work.

## Basic Repository Workflow

```csharp
using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;

// Initialize a repository
var repo = await GitRepository.InitAsync(
    @"C:\work\my-repo",
    new InitOptions { InitialBranchName = "main" });

// Create a file, stage, and commit
File.WriteAllText(Path.Combine(repo.WorkingDirectory, "hello.txt"), "Hello, Masmgr.GitCli!\n");
await repo.StageAllAsync();
var author = new Signature("Alice", "alice@example.com", DateTimeOffset.Now);
var commit = await repo.CommitAsync("Initial commit", author, author);

// Inspect status (sync wrapper is also available and safe under UI SynchronizationContexts)
var status = repo.RetrieveStatus();
Console.WriteLine($"Dirty: {status.IsDirty}, Head: {commit.Id.ShortSha}");
```

## Opening a project and refreshing a view

Use `TryOpenFrom` when a file picker or IDE may return a path outside a repository.
The synchronous form is `GitRepository.TryOpenFrom(path, out var repo)`.
The async form returns a nullable repository. Both propagate Git errors.

```csharp
using System;
using Masmgr.GitCli;
using Masmgr.GitCli.Options;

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
for `Status`. A refresh holds one read slot until it has collected the configured
identity. Coordinated Masmgr.GitCli writes wait for the refresh to finish. External
changes can still occur between commands.

To test application code without launching Git, inject `IRepositorySnapshotProvider`
or a focused interface from `Masmgr.GitCli.Operations`. Pass the corresponding facade
directly, for example `LoadHistory(repo.Commits)`.

```csharp
static System.Collections.Generic.IReadOnlyList<Masmgr.GitCli.Models.Commit> LoadHistory(
    Masmgr.GitCli.Operations.ICommitOperations commits) => commits.GetRecent(10);
```

`IBranchOperations`, `IDiffOperations`, `IIndexOperations` and `INetworkOperations`
also expose subsets of the concrete APIs. Existing `IGitRepository` implementations
keep their original property types.

## Branches, commits and file history

Import `Masmgr.GitCli` to enable the extension methods on both `GitRepository` and
`IGitRepository`. Existing string overloads still accept revision expressions such as
`HEAD~2`. The examples below use an open repository named `repo`.

```csharp
using Masmgr.GitCli;
using Masmgr.GitCli.Options;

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
or `repo.GetInfo().IsHeadUnborn`. Earlier Masmgr.GitCli versions returned a null branch.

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

## Staging paths and reading the configured identity

```csharp
using System;
using Masmgr.GitCli;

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

## Checking one file and staging patterns

```csharp
using Masmgr.GitCli;
using Masmgr.GitCli.Models;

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

Use the exact spelling of each path component with `GetFileStatus`, even on
Windows with `core.ignorecase=true`. If only `Nested/Sample.txt` exists,
`GetFileStatus("nested/Sample.txt")` returns `Nonexistent`. You can pass
`StatusEntry.FilePath` directly.

`GetFileStatus` expects one file. It rejects directories, including moved
directories whose tracked files still appear in Git's output. To inspect
changes under a directory, use `RetrieveStatus` with `StatusOptions.PathSpec`.

Only pass intended Git patterns to the pathspec helpers. Git expands patterns such as
`*.cs` and interprets pathspec magic. The same helpers are available on `repo.Index`.

## Repository Maintenance

`repo.Maintenance.GetGitVersionAsync()` returns a numeric version without
vendor suffixes. Check it before using version-dependent operations such as
`RunAutoAsync()` (Git 2.30+). `WriteMultiPackIndexAsync()` indexes existing packs.

```csharp
using Masmgr.GitCli.Options;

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

See [performance](performance.md) for batch reads and [authentication](authentication.md) for remote operations.
