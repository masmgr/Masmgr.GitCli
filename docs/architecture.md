# GitWrapper architecture

GitWrapper ships as one library. The public API stays compatible with existing
`IGitRepository` and `IGitCommandExecutor` implementations. Internal types separate
repository lifetime, Git operations, concurrency and process execution.

## How a repository command runs

```mermaid
flowchart TD
    Repo[GitRepository] --> Factory[RepositoryFactory]
    Repo --> State[RepositoryStateReader]
    Repo --> Ops[Feature operations]
    State --> Ops
    Factory --> Context[GitRepositoryContext]
    State --> Context
    Ops --> Context
    Ops --> Parsers[Parsers]
    Parsers --> Models[Models]
    Context --> Gate[RepositoryGate]
    Context --> Executor[IGitCommandExecutor]
    Executor --> Default[CliWrapGitCommandExecutor]
    Executor --> Custom[Custom executor]
```

| Responsibility | Owner | Example |
| --- | --- | --- |
| Public entry points and synchronous wrappers | [GitRepository](../src/GitWrapper/GitRepository.cs) | Delegate a status query to `Index` and use `SyncRunner` for synchronous calls |
| Opening, initializing, cloning and discovery | [RepositoryFactory](../src/GitWrapper/Operations/RepositoryFactory.cs) | Lock the clone destination while running Git outside that directory |
| Repository information, HEAD and snapshots | [RepositoryStateReader](../src/GitWrapper/Operations/RepositoryStateReader.cs) | Combine status and identity under a single read lease |
| Command arguments, access mode and exit semantics | [Operations](../src/GitWrapper/Operations) | Interpret a silent exit 1 from a configuration lookup as an absent key |
| Repository commands and lease lifetime | [GitRepositoryContext](../src/GitWrapper/Operations/GitRepositoryContext.cs) | Hold the read slot until the caller disposes the log enumerator |
| Cross-instance and cross-process coordination | [RepositoryGate](../src/GitWrapper/Internal/RepositoryGate.cs) | Wait for readers to finish before admitting an exclusive command |
| Process setup, pipes, timeout, credentials and tracing | [Execution](../src/GitWrapper/Execution) | Scope temporary credentials to one process |
| Git output formats | [Parsers](../src/GitWrapper/Parsers) | Decode NUL-separated status entries into model objects |

The public facade exposes many existing types. Keep command logic in the feature
that owns it. The facade's class coupling exception is documented in
[versioning](versioning.md#building-testing-and-coverage).

## Choosing an access mode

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
- The factory can supply a full `GitCommandRequest` with an explicit access mode
  when the process directory differs from the repository being coordinated.
  The standalone `GitEnvironment` probe has no repository to lock.

For example, `GetSnapshotAsync` on a committed worktree reads metadata, the
worktree root, status and configured identity in four commands under one read
lease. A queued GitWrapper writer waits until the refresh finishes. A bare
repository reads HEAD separately and skips status. Other Git clients and direct
filesystem changes can still affect the result. See
[repository concurrency](performance.md#repository-concurrency) for limits.

## Binary output and custom executors

Operations use the context for all repository I/O. Only the execution layer
uses CliWrap pipes. The built-in executor implements the internal
`IGitOutputReader` capability to consume a live stdout stream. Its callback must
finish before the stream is released. Custom executors use their existing
`ExecuteBinaryAsync` implementation and the context wraps the bytes in a
read-only memory stream. The executor owns that initial allocation.

Both paths use `BlobBatchReader` for batch response validation, including object
types, payload lengths, missing paths and memory budgets. The public
`CatFileBatchParser.Parse` retains its tolerant behavior for callers parsing
already buffered data. Single-file reads on custom executors keep the
`cat-file blob` request form.

## Verifying changes

Run the [solution checks](versioning.md#building-testing-and-coverage).
[RepositoryContextTests](../tests/GitWrapper.Tests/Execution/RepositoryContextTests.cs)
cover nested scopes and cancellation.
[ConcurrencyAndLockingTests](../tests/GitWrapper.Tests/Integration/ConcurrencyAndLockingTests.cs)
exercise real readers and writers.
[CommandArgumentBuilderTests](../tests/GitWrapper.Tests/Execution/CommandArgumentBuilderTests.cs)
check command contracts with a custom executor.
