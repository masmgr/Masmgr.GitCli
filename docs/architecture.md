# Masmgr.GitCli architecture

Masmgr.GitCli ships as one library. The public API stays compatible with existing
`IGitRepository` and `IGitCommandExecutor` implementations. Internal types separate
repository lifetime, Git operations, concurrency and process execution.

## How a repository command runs

```mermaid
flowchart TD
    Repo[GitRepository] --> Factory[RepositoryFactory]
    Repo --> Discovery[RepositoryDiscovery]
    Factory -->|Reinitialize| Discovery
    Repo --> Info[RepositoryInfoReader]
    Repo --> Snapshot[RepositorySnapshotReader]
    Repo --> Ops[Feature operations]
    Snapshot --> Info
    Snapshot --> Ops
    Factory --> Context[GitRepositoryContext]
    Discovery --> Context
    Info --> Context
    Ops --> Context
    Ops --> Parsers[Parsers]
    Parsers --> Models[Models]
    Context --> State[RepositoryState]
    State --> Gate[RepositoryGate]
    State --> Settings[RepositorySettings]
    Settings --> Executor[IGitCommandExecutor]
    Executor --> Default[CliWrapGitCommandExecutor]
    Executor --> Custom[Custom executor]
```

| Responsibility | Owner | Example |
| --- | --- | --- |
| Public entry points and synchronous wrappers | [GitRepository](../src/Masmgr.GitCli/GitRepository.cs) | Delegate a status query to `Index` and use `SyncRunner` for synchronous calls |
| Initialization and cloning | [RepositoryFactory](../src/Masmgr.GitCli/Operations/RepositoryFactory.cs) | Hold the destination lock during setup, including directory creation for init |
| Discovery and validation | [RepositoryDiscovery](../src/Masmgr.GitCli/Operations/RepositoryDiscovery.cs) | Distinguish an exact root from a file or directory inside a worktree |
| Repository information and HEAD | [RepositoryInfoReader](../src/Masmgr.GitCli/Operations/RepositoryInfoReader.cs) | Distinguish a detached HEAD from an unborn branch |
| Worktree status | [StatusQuery](../src/Masmgr.GitCli/Operations/StatusQuery.cs) | Validate pathspecs before taking the read lease and resolve ambiguous branch headers within it |
| Single-file status | [FileStatusQuery](../src/Masmgr.GitCli/Operations/FileStatusQuery.cs) | Match one literal path against worktree and index entries under one read lease |
| Checkout and reset | [CheckoutOperations](../src/Masmgr.GitCli/Operations/CheckoutOperations.cs) | Separate revisions from literal file paths |
| History edits | [HistoryEditOperations](../src/Masmgr.GitCli/Operations/HistoryEditOperations.cs) | Prepare merge, cherry-pick, revert and rebase commands and handle continue and abort requests |
| Line history | [BlameOperations](../src/Masmgr.GitCli/Operations/BlameOperations.cs) | Validate the requested line range and read `blame --line-porcelain` output |
| Diff commands | [DiffArguments](../src/Masmgr.GitCli/Operations/DiffArguments.cs) | Capture one comparison and build the requested output formats from it |
| Network commands | [NetworkArguments](../src/Masmgr.GitCli/Operations/NetworkArguments.cs) | Validate fetch, pull and push options and separate the remote from flags with `--` |
| Branch tracking | [TrackingTargetResolver](../src/Masmgr.GitCli/Operations/TrackingTargetResolver.cs) | Resolve the local branch, remote and destination ref under the caller's lease |
| Snapshot assembly | [RepositorySnapshotReader](../src/Masmgr.GitCli/Operations/RepositorySnapshotReader.cs) | Combine status and identity under a single read lease |
| Command arguments, access mode and exit semantics | [Operations](../src/Masmgr.GitCli/Operations) | Interpret a silent exit 1 from a configuration lookup as an absent key |
| Repository commands and lease lifetime | [GitRepositoryContext](../src/Masmgr.GitCli/Operations/GitRepositoryContext.cs) | Hold the read slot until the caller disposes the log enumerator |
| Repository settings | [RepositorySettings](../src/Masmgr.GitCli/Operations/RepositorySettings.cs) | Capture the executor, credentials and read limits once before discovery or setup |
| Location and locking | [RepositoryState](../src/Masmgr.GitCli/Operations/RepositoryState.cs) | Associate a location and its gate with the captured settings |
| Cross-instance and cross-process coordination | [RepositoryGate](../src/Masmgr.GitCli/Internal/RepositoryGate.cs) | Wait for readers to finish before admitting an exclusive command |
| Process setup, pipes, timeout, credentials and tracing | [Execution](../src/Masmgr.GitCli/Execution) | Scope temporary credentials to one process |
| Diagnostic text | [GitDiagnostics](../src/Masmgr.GitCli/Internal/GitDiagnostics.cs) | Recognize Git messages in the C locale for operations and exception classification |
| Git output formats | [Parsers](../src/Masmgr.GitCli/Parsers) | Decode NUL-separated status entries into model objects |

The public facade exposes many existing types. Keep command logic in the feature
that owns it. The facade's class coupling exception is documented in
[versioning](versioning.md#building-testing-and-coverage).

## Choosing an access mode

The constructor checks the path, directory and repository marker before
creating `RepositorySettings`. `IsValid` also stops at a missing directory or
marker. Ancestor searches only need an existing starting path.
`RepositorySettings` validates the positive reader count and nonnegative
byte limits before choosing an executor or resolving the Git executable.
Init and clone validate their own arguments first and capture the settings
before creating a destination directory.

Each open, init or clone captures `GitRepositoryOptions` before its first Git
command. Discovery and the resulting repository share the same
`RepositorySettings`, including when init reopens an existing worktree.
The built-in executor retains the executable path, timeout and trace callback.
Custom executors and credentials are retained by reference.

Discovery and the opened repository can have different working directories
and lock identities. Each context shares its `RepositoryState` with its nested leases.
Each nested context tracks its own lease and checks its parents before use.
Each buffered operation gets a fresh byte budget from the shared limits.

Choose the access mode where the operation builds its arguments. The gate only
coordinates readers and writers. It does not parse Git command lines.

- Use `QueryAsync` for a known read, such as `config --get`. Binary reads,
  stream copies and log enumeration also use read slots.
- Use `RunExclusiveAsync` for mutations, arbitrary raw arguments and commands
  whose effects are uncertain. For example, `config --unset` is exclusive even
  though it shares a command name with configuration lookups.
- If a result depends on multiple commands, acquire a read or exclusive lease
  before the first command. Pass `lease.Context` to every nested operation.
  Dispose the lease when the last dependent command finishes. A read lease
  rejects exclusive commands and a disposed lease rejects further use.
- The factory and discovery code use `ExecuteSetupAsync` with an explicit access
  mode. Discovery may search ancestors, while init and clone coordinate the
  destination before its Git directory exists. Init takes an exclusive lease
  that skips the usual repository availability check. It checks for an existing
  HEAD, creates the destination directory and runs `git init` under that lease.
  Cancellation while waiting leaves the destination untouched. Reinitialization
  releases the lease before reopening the worktree with the captured settings.
  The standalone `GitEnvironment` probe has no repository to lock.

On a typical committed worktree, `GetSnapshotAsync` reads metadata and the
worktree root together, then checks symbolic HEAD, status and the configured
identity. The four commands share one read lease. A queued Masmgr.GitCli writer
waits until the refresh finishes. A bare repository reads HEAD separately
and skips status. Other Git clients and direct filesystem changes can still
affect the result. See
[repository concurrency](performance.md#repository-concurrency) for limits.

For a single file, `FileStatusQuery` checks the directory on disk, runs
`status` and, if needed, checks `ls-files` under one read lease. Both commands
can match descendants of a directory that no longer exists. Only exact file
matches contribute flags. Git names and descendant prefixes use ordinal
comparison on every platform. On a case-insensitive filesystem, Git can echo
the requested parent spelling for an untracked or ignored file.
`RepositoryPaths` checks path components on disk for those records and existing
directories. `FileStatusQuery.MatchEntries` combines flags using only the
reported entries, the expected name and the result of the spelling check.
A worktree alias can hide an untracked or ignored entry. The index retains
its own spelling even if the worktree changes.
If only descendants match, the path identifies a directory. An unrelated
path raises `InvalidDataException`.

Git status markers `(detached)`, `(NULL)` and `(null)` are also legal local
branch names. A standalone status query checks `symbolic-ref -q HEAD` under
the same read lease when it sees any of these markers. A snapshot already has the
resolved HEAD and reuses it without another command.

Ref names can contain Unicode whitespace. Strip only the delimiters defined by
the Git output format. For example, `symbolic-ref` terminates its result with a
line ending, while `status --porcelain=v2 -z` terminates each header with NUL.

## Child process environment

[RepositoryCommand](../src/Masmgr.GitCli/Operations/RepositoryCommand.cs) clears
inherited repository locations, including `GIT_DIR`, `GIT_WORK_TREE`,
`GIT_COMMON_DIR`, `GIT_INDEX_FILE` and object directory overrides. Discovery,
init and clone start with those locations unset.

Repository commands also clear `GIT_LITERAL_PATHSPECS`, `GIT_GLOB_PATHSPECS`,
`GIT_NOGLOB_PATHSPECS` and `GIT_ICASE_PATHSPECS`. Literal operations such as
file history and subtree listing use `--literal-pathspecs`. Explicit pathspec
queries keep Git's pattern syntax.

Opening a repository uses one `rev-parse --git-dir --is-bare-repository --show-cdup`
query. Git determines whether a worktree exists and reports its location
relative to the starting directory or as an absolute path for an external
`core.worktree`. Inside an administrative directory, Git can omit the last
line. Only a non-bare repository uses the corresponding main or linked
worktree in that case. A linked worktree's marker and the directory used
for commands are tracked separately.

Discovery and `GetInfo` share the parser for the Git directory and bare flag.
Single-path queries accept exactly one nonblank line without NUL and preserve
whitespace in the path. The worktree root from `--show-toplevel` must be fully
qualified. Repository directory comparisons and recognition of the `.git`
marker ignore case on Windows and on case-insensitive macOS volumes. On
macOS, the wrapper queries the volume with `pathconf(_PC_CASE_SENSITIVE)`
using the nearest existing directory for a new destination. If the query
fails, comparisons remain case-sensitive. Where comparisons ignore case,
the lock key uses the uppercased common directory identity. These rules
apply only to repository locations.

For a worktree, the metadata query requests `--show-toplevel` with the Git
directory, bare flag and HEAD reference. A bare repository omits the worktree
field. `RepositoryInfoParser` expects a full ref or `HEAD` in the final field.
A missing HEAD line requires either exit 1 without stderr or Git's specific
ambiguous HEAD diagnostic. The metadata preceding that line must still be valid.
Malformed metadata raises `InvalidDataException`.

`RevisionResolver` compares the reported name with `symbolic-ref -q HEAD`.
[ResolvedHead](../src/Masmgr.GitCli/Operations/ResolvedHead.cs) retains the full
symbolic target. A detached HEAD has no target. A symbolic HEAD outside
`refs/heads/` has a target but no local branch name. Both appear as `HEAD`
in the branch view returned by `GetHead` and `GetSnapshot`.

A tag, branch or symbolic alias named `HEAD` can resolve to another local
branch before the first commit. If the names differ or the name is missing,
`show-ref --verify --quiet` checks the actual local branch. A snapshot reuses
this state and clears any misleading status ID on an unborn branch.

Operations that need the exact tip use `show-ref --verify --hash HEAD`.
A missing HEAD counts as unborn only after confirming an absent local branch.
Unstaging restores from the verified ID with a commit type check, or removes
the selected index entries on an unborn branch.

Branch and tag creation check an omitted target under the same exclusive
lease as the write. A branch starts from the full local ref when available,
so Git can apply `branch.autoSetupMerge`. Otherwise it starts from the tip ID.
Tags use the tip ID. Explicit targets follow Git's revision rules.

Once the repository is open, `GitRepositoryContext.CreateRequest` uses the same
[RepositoryLocation](../src/Masmgr.GitCli/Operations/RepositoryLocation.cs) for
text, raw, binary and streaming commands. It pins the absolute `GIT_DIR` and,
for a worktree, `GIT_WORK_TREE` on every request. The gate derives its
lock identity from the same Git directory. With the built-in executor the
outer lease checks for HEAD and verifies the target of a linked worktree's
`.git` file. If a nested repository disappears, Git cannot silently stage
files in its parent. The parent process environment stays unchanged.

Custom executors must remove each variable whose requested value is null from
the child environment. A standalone `GitCommandRequest` keeps its caller's
environment policy. Its constructor snapshots the arguments and environment
overrides, including explicit removals.

Both repository status and single-file status set `GIT_OPTIONAL_LOCKS=0` in
`GitCommandRequest.EnvironmentVariables` to avoid refreshing the index during
a shared read. Custom executors should apply the supplied environment to the
child process. The default executor combines the request with its locale and
prompt defaults. Direct and raw commands use Git's own optional lock behavior.

## Interpreting Git diagnostics

`GitDiagnostics` matches text. Each operation checks the exit code and decides
what the message means for that command. For example, discovery returns
`null` when Git reports that no parent directory contains a repository.
An invalid explicit Git directory also matches the broader repository error
in `GitExceptionClassifier`, so discovery propagates that failure.

For single-value lookups such as `config --get`, `symbolic-ref -q` and
`rev-parse --verify --quiet`, `GitCommandResult.IsQuietMiss` requires exit 1
with empty stdout and stderr. Even a newline is output. Unexpected failures
go through `GitRepositoryContext.CreateClassifiedException`.

The compound repository information query can write metadata before HEAD
resolution fails. `RepositoryInfoReader` validates the metadata and confirms
the unborn branch before accepting exit 1 without stderr. For a revision
range, `rev-parse --verify` can emit the included and excluded IDs before
returning 1. `RevisionRangeParser` validates the whole expansion before
a single-commit lookup returns null. Commands such as `diff --quiet` and
`merge-base --is-ancestor` interpret exit 1 according to their own contracts.

## Network and history operations

`NetworkArguments` builds complete fetch, push and pull commands. For tracking
operations it validates and captures the flags before the first asynchronous
lookup. `NetworkOperations` acquires an exclusive lease, asks
`TrackingTargetResolver` for the local ref, remote and destination, then passes
that target to the prepared builder. The lease covers both `for-each-ref` and
the remote command. An explicit push remote uses the local branch name as the
destination. A configured upstream can have a different name.

`MergeCommand` captures the operation, HEAD, merge target and pre-existing
conflicts in `MergeState` under the same exclusive lease used for the mutation
and result checks. The initial `git ls-files --unmerged -z` probe allows
`MergeResultInterpreter` to preserve the original Git error on an already
conflicted index.

With a previously clear index, a failed command triggers a diff for unmerged
paths. Merge, squash, pull and rebase also run this extra diff after a zero
exit code because restoring an autostash can leave conflicts. Git configuration
can enable this behavior. If both the command and the diff fail, the original
command error takes precedence. A failed diff after a successful command raises
the diff error.

## Diff commands

`DiffArguments` validates the options and revisions and copies the pathspecs
before the first await. `DiffOperations.CompareAsync` uses that same comparison
for `--name-status` and `--numstat` under one read lease. Each command gets its
own argument list. Only the patch builder applies `ContextLines` as `-U`.
The raw, name-only and name-status queries each run one command.

## Incremental history

`CommitLogReader` resolves the default HEAD before starting a full, summary,
file or streamed history query. It returns empty history for an unborn branch
without running `git log`. Otherwise it passes the verified ID with `^{commit}`
to Git under the same read lease. Explicit revisions and ranges go directly
to `git log`. Every log failure propagates to the caller.

Single-commit reads validate exactly one complete record against the resolved
commit ID. `LookupAsync` resolves the revision with `rev-parse`. `GetHeadCommit`
and the read after `CommitAsync` add `--dereference` to the exact HEAD query so
an annotated tag supplies its peeled ID in the same command. The read after
a commit stays under the write lease.

`QueryByAsync` and `StreamAsync` use the same NUL-separated fields from `git log -z`.
Each full record has ten NUL-terminated fields. Each summary has four.
Custom executors must keep the final NUL even for empty fields. A partial
record raises `InvalidDataException` on buffered reads or at the end of
enumeration. The public `LogParser.Parse` still accepts its original format.
For streamed history, the executor writes raw output to `CommitRecordStream` via
`ExecuteToStreamAsync`. Custom executors must preserve all bytes, including NUL,
CR and LF. Splitting stdout into lines loses the original message endings.
The stream decodes each complete UTF-8 field and passes it to the same record
parser as buffered history. `CallbackStream` waits for the consumer to advance
before publishing the next commit or blob. Disposing the enumerator stops the
producer and releases its read lease.

## Binary output and custom executors

`FileContentReader` handles single files. Before taking a read lease,
`FileBatchReader` creates one [TreePath](../src/Masmgr.GitCli/Internal/TreePath.cs)
per distinct input spelling. The original string is the result key. Tree
queries, fallback requests and individual reads for paths containing line
breaks all use the same normalized path.

[TreeBatchLookup](../src/Masmgr.GitCli/Operations/TreeBatchLookup.cs)
uses `TreeQueryPlanner` to split large requests into literal tree queries.
When several queries are needed, it resolves the tree once. If a lookup cannot
provide all blob IDs, the fallback uses that same tree for path-based requests.

A path containing a line break cannot fit in a single `cat-file --batch`
request line. `FileContentReader` first resolves it with `rev-parse` under
the same lease. The ID reader checks the response header against that ID.
Only unresolved path requests use the path reader.
A malformed ID returned by a successful resolution or a mismatched blob ID
raises `InvalidDataException`. Invalid input to the public `ObjectId`
constructor still raises `ArgumentException`.

`BlobBatchExecutor` sends paths or object IDs to `cat-file --batch`. All reads
in a batch share one byte budget, including copies for distinct paths that
refer to the same blob. Each distinct result key consumes its payload size once.

`FileContentReader` copies a custom executor's buffer when returning a byte
array, including individual reads for paths containing line breaks in a
batch. Text decoding consumes the original buffer directly. Streaming reads
already allocate independent arrays when buffering a blob.

`ArchiveOperations` validates the export options before acquiring an exclusive
lease. It creates the output directory and runs `git archive` inside that lease.

Operations use the context for all repository I/O. Only the execution layer
uses CliWrap pipes. The built-in executor implements the internal
`IGitOutputReader` capability to consume a live stdout stream. Its callback must
finish before the stream is released. Custom executors use their existing
`ExecuteBinaryAsync` implementation and the context wraps the bytes in a
read-only memory stream. Both modes keep the read slot through consumption,
including callbacks, suspended enumeration, copying and text decoding.
Failure, cancellation and early disposal also release the slot.

An executor may reuse its array for a later command once the previous read
has finished consuming it. For a single reusable buffer, dedicate the executor
to one repository with `MaxConcurrentReads = 1` and serialize any direct calls.
Overlapping operations need separate buffers or immutable data. Returning
from `ExecuteBinaryAsync` alone does not signal the end of consumption.

Both paths use `BlobBatchReader` for batch response validation, including object
types, payload lengths, missing paths and memory budgets. `BlobHeaderParser`
checks full IDs, the blob type and a decimal 64-bit length. Buffering checks
the byte budget and array size before allocating the payload. `BatchInput` owns the
shared buffer and checks the final LF and end of output. `BlobStream` limits
each consumer to one payload. The public
`CatFileBatchParser.Parse` retains its tolerant behavior for callers parsing
already buffered data. Single-file reads on custom executors keep the
`cat-file blob` request form.

## Verifying changes

Run the [solution checks](versioning.md#building-testing-and-coverage).
[RepositoryContextTests](../tests/Masmgr.GitCli.Tests/Execution/RepositoryContextTests.cs)
cover nested scopes, configuration snapshots, byte budgets and cancellation.
[ConcurrencyAndLockingTests](../tests/Masmgr.GitCli.Tests/Integration/ConcurrencyAndLockingTests.cs)
cover reader limits, cancellation and lock recovery.
[ParallelRepositoryTests](../tests/Masmgr.GitCli.Tests/Integration/ParallelRepositoryTests.cs)
check parallel reads and commits across repository instances.
[QueuedWriterTests](../tests/Masmgr.GitCli.Tests/Integration/QueuedWriterTests.cs)
use `ObservedGitCommandExecutor` to queue a writer after a specific command
inside a lease. For example, a writer queued during a snapshot must wait
until the final identity query finishes.

The queued writer tests use separate deadlines for repository preparation,
asynchronous opens and the measured operation. `ConcurrencyTestTrace` records
elapsed time for command starts, completions, writer queueing and lease
release. A timeout reports the last completed step. The synchronous and
asynchronous blob enumeration tests each check that another read can acquire
the only available slot after early disposal.

[BlobBufferLifetimeTests](../tests/Masmgr.GitCli.Tests/Execution/BlobBufferLifetimeTests.cs)
check completion, cancellation and early disposal with buffered and streaming
executors.

[CommandValidation](../tests/Masmgr.GitCli.Tests/Execution/CommandValidation.cs)
checks that rejected arguments never reach Git. Setup, revision, path,
numeric option and network tests group the checks by input type.
[Execution tests](../tests/Masmgr.GitCli.Tests/Execution) check arguments by feature.
Repository setup, command environments, metadata and Git installation probes
have separate fixtures. For object reads, keep direct file reads, batch
protocols and tree lookups in their respective fixtures.
Use `RecordingGitCommandExecutor.SingleRequest` to find a command by name.
Use `TakeRequests()` to inspect one group of calls and start a fresh recording.
All output modes consult `Respond`, then `CommandResults`, then the default
result. When the callback returns no result, `BinaryOutputs` can supply raw
bytes for a specific command in binary and stream tests.
Use `RecordingGitCommandExecutor.Streaming` to exercise the
`IGitOutputReader` callback. The default recorder exercises the buffered path.
All modes honor `ThrowOnNonZeroExitCode`. A failed streaming command can
deliver partial output before it throws, just like the built-in executor.
Assert order when the sequence matters, as in
[SyncWrapperTests](../tests/Masmgr.GitCli.Tests/Execution/SyncWrapperTests.cs).
[SyncRunnerTests](../tests/Masmgr.GitCli.Tests/Execution/SyncRunnerTests.cs) check
context handling without starting Git. The
[synchronization context integration test](../tests/Masmgr.GitCli.Tests/Integration/SynchronizationContextTests.cs)
records any callbacks posted to the blocked caller during a real Git workflow.

Group [integration tests](../tests/Masmgr.GitCli.Tests/Integration) by feature.
Keep a multi-step scenario together when later assertions depend on earlier
state. Give unrelated operations their own repository fixtures. Parser examples
live in [Parsers](../tests/Masmgr.GitCli.Tests/Parsers). Round-trip properties live
in [Properties](../tests/Masmgr.GitCli.Tests/Properties), alongside the shared
`ParserPropertyTests.AllParsers_NeverCrashOnArbitraryStrings` check. Use
`GitRelativePath` for portable, single-line paths and `NullDelimitedPath` for
Git's `-z` records, where tabs and line breaks are valid path characters.
