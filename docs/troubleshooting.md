# Troubleshooting

Start under the same account and working directory as the application. Run
`dotnet run --project samples/RepositoryInspector -f net10.0 -- .` from the
source checkout, replacing the final dot with the path to inspect. Omit the
path for a Git installation check only.

| Symptom | What to check | Action |
| --- | --- | --- |
| `GitNotFoundException` | Run `git --version` as the application user. Check executable permissions and PATH. | Set `GitRepositoryOptions.GitExecutablePath` and pass the same options to the probe and repository. |
| Unsupported option or version | Inspect `GitEnvironment.GetInfo().Version`. | Compare with the [feature requirements](compatibility.md#runtime-and-git-versions). |
| `RepositoryNotFoundException` | The constructor expects an exact repository root. | Use `TryOpenFrom` for nested files and directories. Check the path exists. |
| Discovery throws a Git error | Run `git rev-parse --git-dir` at the same location. | Resolve configuration errors or ownership issues before retrying. |
| No tip or branch name | Read `GetInfo().IsHeadUnborn` and `IsHeadDetached`. | Create the initial commit or check out the intended local branch before publishing. |
| No worktree | Inspect `GetInfo().IsBare`. | Use history and object APIs. Avoid staging and status commands in a bare repository. |
| `EmptyCommitException` | Inspect `RetrieveStatus().AllStaged`. | Stage the intended files. Ignored files alone do not make the tree dirty. |
| `LockedFileException` | Check for another Git process or editor using the repository. | Wait for active operations and serialize writers. Investigate stale locks before removing anything. |
| `GitAuthenticationException` or SSH failure | Check the remote name, transport, credential source and known hosts. | Follow [RemoteInspector](authentication.md). Verify host identity before trusting a new key. |
| No upstream or rejected push | Review `git branch -vv` and fetch the intended remote. | Set tracking on first publication. For `NonFastForwardException`, review divergence and integrate before retrying. |
| Merge requires action | Inspect `HasConflicts`, `ConflictedFiles` and `RequiresCommit`. | Follow the [merge result guide](compatibility.md#handling-merge-results). |
| Timeout or cancellation | Check per-command timeout and caller cancellation separately. | Inspect status and refs before retrying a write. Cancellation does not roll back earlier commands. |
| A .NET Framework command waits after Git exits | Check the resolved CliWrap package and the DLL loaded by the application. | Restore the [pinned dependency](installation.md#installation) and remove conflicting version overrides. |
| Package changes are missing | Check the selected feed and restored version. | Pack a distinct local version and restore with the [local feed instructions](installation.md#installation). |

For other Git failures, capture the exception type, exit code, Git version and
a minimal reproduction. Review stderr and traces for private paths and credentials
before sharing them. Use [command tracing](quick-start.md#opening-a-project-and-refreshing-a-view)
to identify slow operations.

### Diagnosing a blob callback timeout

The built-in executor includes callback time in the command timeout. Pass the
callback token to asynchronous reads and other work. A caller cancellation
raises `OperationCanceledException`. A command timeout raises `TimeoutException`.

Run `BlobStreamingTests` with `--logger "console;verbosity=detailed"` to compare
caller cancellation and command timeout. The test output records when the
callback starts, receives cancellation and finishes, followed by the command
status. If cancellation reaches the callback but the command stays pending,
check process and pipe completion.

### Diagnosing a process completion hang on .NET Framework

In affected CliWrap builds, the process exit task and all three pipe tasks
can be complete while the internal `WhenEach` iterator is suspended after
yielding a result. Its private `ManualResetValueTaskSourceCore` can create
different completion sources for the producer and the waiting continuation.
This wait can persist even after cancellation. Increasing the command timeout
does not restore a missed notification.

Before changing the pinned version, run the full solution tests in parallel
repeatedly, including the .NET Framework short-command and early-exit tests.
