# Compatibility

Masmgr.GitCli delegates to an installed Git CLI. Migrating an application requires
changes to its API calls and deployment. The comparison baseline is LibGit2Sharp
0.30.0. The [repository tests](../tests/Masmgr.GitCli.CompatibilityTests/RepositoryCompatibilityTests.cs)
and [consumer workflows](../tests/Masmgr.GitCli.CompatibilityTests/ConsumerWorkflowTests.cs)
compare both libraries on shared temporary repositories.

## Runtime and Git versions

| Consumer | Library asset | Verification |
| --- | --- | --- |
| .NET 10 | net10.0 | Tests and samples |
| .NET Framework 4.8 on Windows | netstandard2.0 | Tests and samples |
| Other .NET Standard 2.0 consumers | netstandard2.0 | No dedicated runtime suite |

Core commands require Git 2.23+. Changed-path commit graphs require 2.27,
initial branch selection 2.28, automatic maintenance 2.30 and geometric repacks
2.31. Use Git 2.31+ for the full test suite. See [installation](installation.md).

## Behavioral coverage

| Area | Comparison | Migration considerations |
| --- | --- | --- |
| Opening and HEAD | Root, nested path, unborn and detached HEAD | Opt into ancestor discovery. A snapshot has null status for a bare repository. |
| Status and staging | Combined flags, missing and ignored files, renames, conflict paths, wildcard staging | Use explicit pathspec helpers for patterns. A single path filter can hide rename pairs. |
| History and identity | Signature, offset, subject, message endings and bounded linear history | Equal commit timestamps can produce a different order and a different subset under a limit. Compare by ID when order is incidental. |
| Tags and objects | Annotated tag, binary, empty and missing blobs, batch reads at a pinned revision | Masmgr.GitCli peels commit tags. LibGit2Sharp may need `^{commit}`. A missing blob returns null. |
| Remotes | Advertised refs, local push, tracking and pull with different branch names | Tests use local remotes. Live HTTPS and SSH authentication depends on the host environment. |
| Advanced operations | API mapping only for maintenance, worktrees, submodules and archives | No claim of equivalent LibGit2Sharp behavior. Test relevant workflows against your Git versions. |

## LibGit2Sharp migration mapping

Start with the [migration guide](libgit2sharp-migration.md) for behavior differences
and paired examples covering discovery, history, commits and reading file content.
Use the table below to locate individual operations.

| LibGit2Sharp | Masmgr.GitCli (Async / Sync) |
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
If the directory has no `.git` file, `.git` directory or `HEAD` file, the constructor
throws `RepositoryNotFoundException` and `IsValid` returns false. These checks
precede read limit validation and Git executable lookup.
Use `GitRepository.OpenFrom(subdirectory)` when you intend to work on the enclosing
repository. This matters for operations such as `StageAll()` that affect the whole worktree.
Discovery and validation propagate Git failures such as malformed configuration.
Pass root-relative paths to file operations. This also affects relative arguments to `ExecuteRaw`.

Opening, initializing or cloning a repository captures its settings before the
first Git command. Changing `GitRepositoryOptions` during discovery or
reinitialization no longer changes the resulting repository. Reuse the options
with a new call to apply different settings.

On Windows, opening the Git directory as `.git`, `.Git` or `.GIT` selects the same
worktree and lock. Git directory discovery rejects malformed path output,
including extra lines or NUL characters. The reported worktree root must be
fully qualified, so a Windows drive-relative path such as `C:folder` is invalid.

For a bare repository, `WorkingDirectory` is the bare repository directory and worktree operations remain unavailable.
This also applies when the bare directory is named `.git`. When opening a
repository with `core.worktree`, Masmgr.GitCli uses the worktree resolved by Git
for file operations. Reopen the repository after changing that setting.
For a separate Git directory created with `--separate-git-dir`, open the
checkout containing the `.git` file. Opening the administrative directory
alone raises `InvalidDataException` if its worktree cannot be determined.

### Migrating status and commit handling

| Previously in Masmgr.GitCli | Current behavior |
| --- | --- |
| On Windows, a directory with different casing could be rejected only while it existed on disk. | `GetFileStatus` matches worktree-relative names case-sensitively. A case-only variant with no matching file or Git status returns `Nonexistent`. |
| `GetFileStatus` could combine the changes under a moved or deleted directory. | A directory raises `ArgumentException` even when only its descendants remain in Git. A replacement file reports only its own flags. |
| `status.Staged` included every indexed change. | `Staged` contains staged modifications to existing files. Use `AllStaged` for additions, modifications, deletions, renames and type changes together. |
| `RetrieveStatus()` omitted ignored entries. | Use `new StatusOptions { IncludeIgnored = false }` to retain the former behavior. |
| `Commit.Message` discarded trailing line breaks. | Both buffered and streamed history preserve CR, LF, CRLF and a missing final newline. Use `MessageShort` for a subject line. |
| A range could return a single commit from `LookupCommit`. | Use `repo.Commits.GetRange("v1", "v2")` for ranges. Single-commit lookups and ID resolution return null for `v1..v2`. |

```csharp
var status = await repo.RetrieveStatusAsync();
foreach (var entry in status.AllStaged)
{
    Console.WriteLine($"{entry.State} {entry.FilePath}");
}
```

### Validating inputs

File paths and pathspec entries must be nonblank and free of NUL characters.
`ReadFilesBatch` now rejects null or blank entries with `ArgumentException`.
Remove unused entries before passing a collection. To list the entire tree,
omit `ListTree`'s optional `subPath` or pass `null`. Literal paths can still
start with a dash. `GitCommandRequest` keeps a read-only copy of its arguments.
Raw command arguments can be empty but cannot be null or contain NUL.

The `subPath` in `ListTree` and the path in `GetFileHistory` are literal,
including names beginning with pathspec magic such as `:(glob)`. Repository
commands, including `ExecuteRaw`, clear inherited pathspec settings. Pass
explicit Git options for raw commands or use a standalone `GitCommandRequest`
to control the environment.

Tree listings, archive filters and single or batch file reads normalize
backslashes to forward slashes and remove leading slashes. A path that becomes
empty or whitespace-only, such as `/`, raises `ArgumentException` before Git
runs. Batch results keep the caller's original path keys.

Omit an optional revision or branch name, or pass `null`, to use its default.
Empty and whitespace-only targets now raise `ArgumentException` before Git runs.
For example, `Reset(ResetMode.Hard, " ")` can no longer discard changes by
falling back to HEAD. The same validation applies to optional filters, archive
prefixes, merge and stash messages, and pruning expiration values.
An explicit `Reset` revision must resolve even when a file has the same name.
Use `Unstage` to remove a file from the index without resetting HEAD.

| Option | Null or omitted | Empty collection |
| --- | --- | --- |
| `CleanOptions.PathSpec` | Clean the whole worktree according to the other flags | Return an empty result without running Git, including in dry runs |
| Status, log, diff or archive `PathSpec` | Include all paths | Throw `ArgumentException` |
| `FetchOptions.RefSpecs` | Use Git's defaults | Throw `ArgumentException` |

Repository operations clear inherited repository locations in the child
environment. An open instance sets `GIT_DIR` and, where applicable,
`GIT_WORK_TREE` to its original paths. With the built-in executor a missing
repository or a redirected linked worktree raises `RepositoryNotFoundException`.
Call `OpenFrom` again to intentionally search for an enclosing repository.
To target a separate index or Git directory explicitly, pass a
standalone `GitCommandRequest` to an executor. Custom executors should follow
the [child process environment contract](architecture.md#child-process-environment).

Undefined enum values and invalid numeric options raise `ArgumentOutOfRangeException`.
Log limits, skip counts, diff context lines and stash indices start at zero.
Clone and fetch depths, mainline parent numbers and blame line numbers start at one.
The last blame line must be at or after the first.

### Reading files and worktrees

`ReadFileBytes` returns a caller-owned array. `ReadFilesBatch` returns a
separate array for each distinct key with data. Callers can modify the bytes without
changing another result or a custom executor's buffer.

A missing revision or path returns `null` from `ReadFileBytes` and `ReadFileText`,
a `null` entry from `ReadFilesBatch`, and `false` from `CopyFileToStream`.
A directory at the requested path causes `InvalidDataException` in all four APIs.
For direct `cat-file blob` requests, custom executors should preserve Git's
exit code and C-locale diagnostics so the wrapper can distinguish lookup
failures from other Git errors.

`Worktrees.List()` reports a null `HeadId` before the first commit, including
when Git prints an all-zero SHA-1 or SHA-256 ID.

When a tag, branch or symbolic alias is named `HEAD`, `GetInfo`, `GetHead`,
`GetHeadCommit` and `GetSnapshot` follow the repository's actual HEAD.
Before the first commit on the current branch, `GetHeadCommit` returns
null and the snapshot has no tip ID. Both `Unstage` and `UnstageByPathSpec`
remove the selected entries from the index and keep the working files,
including edits made after staging. Any version held only in the index
is discarded when you unstage the file.

When the start point is omitted, `Branches.Add`, `Tags.Add` and
`Tags.AddAnnotated` throw `InvalidOperationException` on an unborn branch,
even if a different ref is named `HEAD`. No ref is created or overwritten.
Pass a target explicitly to use Git's revision lookup rules.

Explicit revision lookups such as `ResolveId("HEAD")` and `Lookup("HEAD")`
follow Git's revision name resolution. They and standalone `RetrieveStatus()`
can report a different ref's commit on an unborn branch.

`GetSnapshot` and `RetrieveStatus` preserve real local branches named
`(detached)`, `(NULL)` or `(null)`. When HEAD points to a tag or remote-tracking ref,
`IsHeadDetached` is false, the local branch name is null and both `GetHead`
and the snapshot use `HEAD` as the canonical name. The standalone porcelain
parser has no repository context and keeps its original marker handling.

Branch queries use Git's `%(symref)` field to skip symbolic remote aliases.
Direct remote refs such as `origin/release/HEAD` remain visible. The public
`RefParser.BranchFormat` still has six fields, so parsing that legacy format
retains the suffix check when no symbolic target field is available.

Masmgr.GitCli preserves leading and trailing Unicode whitespace in branch names,
upstream names, remote refs and worktree branch refs. For example, a branch
named `main` and one named `main` followed by U+3000 are distinct.

`Maintenance.Clean` and `Submodules.List` preserve whitespace at the edges
of the path reported by Git. A dry run and the corresponding removal use
the same path parsing rules.
For uninitialized and conflicted submodules, a trailing parenthesized
suffix such as `lib (copy)` is part of the path. Only checked-out modules
can have a separate description.

During a conflict, Git can report both an unmerged and a modified record for
one path. `Diff.Compare` pairs each record with its own line counts in
occurrence order, so each set of changes contributes to the totals once.

`BlameLine.LineContent` preserves embedded carriage returns. LF and CRLF
both terminate a line.

### Handling missing commits and failures

`repo.Commits.Lookup(revision)` and `repo.Commits.ResolveId(revision)` return
`null` when Git cannot resolve the commit, including an unborn HEAD with no
other ref of that name.
Lookup resolves one commit ID before reading its details. Once resolved,
`Lookup` and `GetHeadCommit` require a single complete record with that ID.
An empty, truncated, extra or mismatched response raises `InvalidDataException`.
For an annotated tag, the expected ID is the peeled commit ID.
Use `ResolveId` if you only need the ID. Use a history query to load many
commits at once.
Git command failures such as running outside a repository now propagate as `GitException` subclasses.
Catch `RepositoryNotFoundException` separately when the application can prompt for another directory.

When Git cannot resolve HEAD, Masmgr.GitCli checks that it points to an absent local
branch before treating it as unborn. A broken ref or a missing commit object
raises a `GitException` before `Unstage` changes the index. A normal committed
HEAD still needs only one lookup before unstaging.

Before the first commit, `QueryBy`, `QuerySummaries`, `GetRecent`,
`GetFileHistory` and `StreamAsync` return empty history when the revision
is omitted, even if another ref is named `HEAD`. Explicit revisions and
ranges retain Git's lookup rules. Git errors propagate as `GitException`,
including errors after partial output.

Custom executors should return exit code 1 with both output streams empty
to signal an absent configuration value, symbolic ref or revision in a quiet
lookup. Providing partial output with that exit code raises a `GitException`.
A compound repository information query can still return the repository
metadata when HEAD is unborn. Single-commit queries accept a complete Git
range expansion for a range argument and return `null`.

`Config.Get` returns `null` for an absent key and an empty string for an empty
value. An invalid key reported by Git now raises a `GitException`. Callers that
previously treated invalid keys as absent should validate the key or handle
the exception.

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
The merge message and remote name do not select a merge strategy. For example,
a message of `--squash` still leaves a regular no-commit merge pending even
when both trees are identical.
`CommitId` remains the resulting HEAD on success, including the unchanged HEAD for a pending commit.
On conflicts, `CommitId` is null and `ResultingHeadId` reports the actual HEAD
when available. A merge, pull or rebase can advance HEAD and then encounter
conflicts while restoring an autostash. Check `HasConflicts` and inspect
`ConflictedFiles` before proceeding, even when HEAD has advanced.
If the index already contained conflicts when the operation started, a failed
command raises a `GitException` with its original diagnostics. Use
`RetrieveStatus().Conflicted` to inspect those earlier conflicts.

For remote selection and tracking behavior see [authentication and remote operations](authentication.md).
