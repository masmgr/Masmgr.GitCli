# Migrating from LibGit2Sharp

Start with the [installation and Git probe](installation.md). Run the probe
under the same account as the application. This matters for services, build agents
and desktop applications launched before a PATH change.

The examples use the LibGit2Sharp 0.30 API referenced by this repository's benchmarks.
Each pair assumes separate source files. If both libraries share a file, use aliases
such as `using Legacy = LibGit2Sharp;` to disambiguate model names.

## What changes at runtime

| Concern | LibGit2Sharp | Masmgr.GitCli |
| --- | --- | --- |
| Deployment | Uses native libgit2 binaries. | Starts the installed Git CLI. Check the version and executable path before deployment. |
| Lifetime | Dispose the repository with `using`. | A repository holds configuration and operation objects. It needs no disposal. Dispose streams you open and finish or dispose async enumerators. |
| Opening | The constructor opens the repository immediately. | The constructor validates the exact directory. Use `OpenFrom` to search parent directories. Malformed Git configuration raises an error during discovery. |
| Status | `Staged` lists modifications to existing files. Ignored entries appear by default. | The same defaults apply. Use `AllStaged` for all indexed changes, including renames. Use `IncludeIgnored = false` to skip ignored entries. |
| Commit text | `Message` includes trailing line breaks. | Trailing newlines are preserved. Use `MessageShort` for display and `GetRange` for revision ranges. |
| Creation | `Repository.Init` and `Repository.Clone` return paths. | `GitRepository.Init` and `GitRepository.Clone` return usable repository instances. |
| Paths | Existing code may pass a path from `Repository.Discover`. | `Discover` returns the Git directory. File operations use paths relative to the worktree root. Use `IsValid` for an exact location and `IsInsideRepository` to search parents. |
| References | Code often navigates from `Head` to `Tip` and `Parents`. | `Branch.TipId` and `Commit.Parents` contain IDs. Fetch details explicitly. A branch argument uses the current ref. A commit or ID pins a revision. |
| History | LINQ can limit an enumeration. | `QueryBy()` materializes the result. Use `GetRecent(n)`, `LogOptions.MaxCount` or `StreamAsync()` to bound work or memory. |
| Identity and hooks | Applications commonly supply explicit signatures and credentials. | Git reads configuration for the process account. Check commit signing, filters, hooks and credential helpers in the deployment environment. A hook can reject a commit. |
| Authentication | Remote callbacks can supply credentials. | Set operation credentials or `GitRepositoryOptions.DefaultCredentials`. Terminal prompts are disabled. See [authentication examples](authentication.md). |
| UI responsiveness | Existing handlers may be synchronous. | Sync methods block the calling thread. Prefer async calls with cancellation for UI work, network transfers and large histories. |

## 1. Show the current branch and recent commits

Here `path` can be a subdirectory inside a working tree. Both versions stop when
there is no enclosing repository. A bare repository has no working tree to inspect.

**LibGit2Sharp**

```csharp
using System;
using System.Linq;
using LibGit2Sharp;

var discovered = Repository.Discover(path);
if (discovered == null) return;

using var repo = new Repository(discovered);
Console.WriteLine(repo.Info.IsHeadDetached ? "(detached)" : repo.Head.FriendlyName);
foreach (var commit in repo.Commits.Take(10))
{
    Console.WriteLine(commit.MessageShort);
}
```

**Masmgr.GitCli**

```csharp
using System;
using Masmgr.GitCli;
using Masmgr.GitCli.Exceptions;

try
{
    var repo = await GitRepository.OpenFromAsync(path);
    Console.WriteLine(await repo.GetCurrentBranchNameAsync() ?? "(detached)");
    foreach (var commit in await repo.Commits.GetRecentAsync(10))
    {
        Console.WriteLine(commit.MessageShort);
    }
}
catch (RepositoryNotFoundException)
{
    return;
}
```

An initial branch has a name before it has a commit. Test `GetHeadCommit() == null`
for that case. A detached HEAD can have a commit even though `GetCurrentBranchName()`
returns null. See the [runnable inspector](../samples/RepositoryInspector/Program.cs).

## 2. Commit selected files with the configured identity

Run these examples in a disposable working copy with changes to the two named files.
A normal commit includes **all** staged changes. Check the existing index first if
another tool or user may have staged unrelated work.

**LibGit2Sharp**

```csharp
using System;
using LibGit2Sharp;

using var repo = new Repository(path);
var author = repo.Config.BuildSignature(DateTimeOffset.Now)
    ?? throw new InvalidOperationException("Configure user.name and user.email.");
Commands.Stage(repo, new[] { "README.md", "src/Program.cs" });
var commit = repo.Commit("Update usage example", author, author);
Console.WriteLine(commit.Sha);
```

**Masmgr.GitCli**

```csharp
using System;
using Masmgr.GitCli;

var repo = GitRepository.OpenFrom(path);
var author = repo.GetDefaultSignature()
    ?? throw new InvalidOperationException("Configure user.name and user.email.");
repo.Stage("README.md", "src/Program.cs");
var commit = repo.Commit("Update usage example", author, author);
Console.WriteLine(commit.Sha);
```

Use `Config.BuildSignature(when)` to preserve a specific timestamp. For a cancellation
token, pass the paths as a collection to `StageAsync`. Stage paths are literal.
Use `StageAll()` only when every working-tree change belongs in the commit.

## 3. Read a file from a tag without checking it out

These versions copy the original bytes into a caller-owned `Stream destination`.
They leave the destination open. The sample expects a regular file at the given path.

**LibGit2Sharp**

```csharp
using System;
using LibGit2Sharp;

using var repo = new Repository(path);
var commit = repo.Lookup<Commit>("v1.0^{commit}")
    ?? throw new InvalidOperationException("Missing release.");
var blob = commit["README.md"]?.Target as Blob;
if (blob == null) return;
using var source = blob.GetContentStream();
source.CopyTo(destination);
```

**Masmgr.GitCli**

```csharp
using System;
using Masmgr.GitCli;

var repo = await GitRepository.OpenFromAsync(path);
var commit = await repo.LookupCommitAsync("v1.0")
    ?? throw new InvalidOperationException("Missing release.");
if (!await repo.Objects.CopyFileToStreamAsync(commit, "README.md", destination))
{
    return;
}
```

The LibGit2Sharp example explicitly peels an annotated tag with `^{commit}`.
Masmgr.GitCli resolves the target commit automatically. For many files, pass paths
from `CompareFileNames` to `ReadFilesBatch` to reduce
process launches. For a report without file contents, see the
[release comparison sample](../samples/ReleaseReport/Program.cs).

## 4. Check the source before pulling

Use `repo.Network.Pull()` for the configured upstream. To select a different branch,
pass the remote too, for example `repo.Network.Pull("origin", "topic")`.
A branch without a remote throws before the fetch starts. See the
[network option rules](authentication.md#selecting-a-remote-and-branch) for validation details.

## Verify the migration

1. Compare the selected repository root, branch name and HEAD ID in both implementations.
2. Check missing refs, an initial branch, detached HEAD, and any linked worktrees your application uses.
3. Compare status and staged changes before enabling writes. Test hooks and authentication in a disposable clone.
4. Check [merge outcomes](compatibility.md#handling-merge-results) before treating a successful command as a new commit. Handle cancellation independently from Git failures.
5. Remove the application's LibGit2Sharp dependency once its remaining call sites have migrated.
