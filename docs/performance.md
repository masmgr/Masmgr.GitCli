# Performance

Each Git command starts a process. Async calls keep the caller responsive.
To reduce total work, start with the amount of data the caller needs.

| Task | Preferred API | Cost to consider |
| --- | --- | --- |
| Refresh a worktree view | `GetSnapshotAsync` | Four commands for a normal committed worktree. A missing or conflicting HEAD name can require an additional exact branch check. |
| Show only branch name | `GetCurrentBranchNameAsync` | One symbolic-ref query. Detached and non-local HEADs return null. |
| Inspect a list of changes | `RetrieveStatusAsync` | One status call, plus a symbolic-ref query only when Git reports `(detached)`, `(NULL)` or `(null)`. Disable ignored entries if they are unnecessary. Inspecting clean paths individually may take two commands per file. |
| List recent subjects | `QuerySummariesAsync(new LogOptions { MaxCount = 50 })` | Limits work in Git and skips full bodies. Use `StreamAsync` to consume large histories incrementally. |
| Resolve a revision | `ResolveIdAsync` | Use the resulting ID to pin later reads. A successful full lookup also reads the commit. |
| Compare file names | `CompareFileNamesAsync` | Skip rename detection only if additions and deletions are sufficient. |
| Read many files | `ReadFilesBatchAsync` | One batch process, plus literal tree lookups for large path lists. Multiple lookups share a pinned tree ID. Split large sets to bound the total bytes retained. |
| Copy one large file | `CopyFileToStreamAsync` | Streams bytes to the destination. Check its Boolean result. |

With a committed HEAD, a default history query runs two commands,
`show-ref` and `log`. This includes file history, summaries and streams.
An explicit revision or range uses one `log` command. An unborn branch takes
three checks (`show-ref`, `symbolic-ref`, `show-ref`) and skips the log.
A successful `CommitAsync` runs `commit`, `show-ref` and `log` to return the
verified commit.

For a [command tracing example](quick-start.md#opening-a-project-and-refreshing-a-view),
measure after opening the repository. Record command counts and elapsed times on
representative repositories. Keep trace output private as it can include local paths.

Single-file status can check each path component on disk to distinguish
case aliases. For many files, use one `RetrieveStatusAsync` call when you
only need the changes. The scale test
`UntrackedFiles_MeasureSpellingChecksAtDifferentDepths` times the filesystem
checks for 128 files separately from Git startup. Run it with detailed
console logging to compare results on the target filesystem.

## Repository concurrency

`GitRepository` automatically coordinates synchronous and asynchronous commands.
Up to four reads can run at once per repository by default. Fetch, checkout, commit,
maintenance and other updates run exclusively. Once an update acquires the admission
lock, it waits for active readers to finish and blocks new readers until it exits.
Independent repositories can progress at the same time.
Raw commands always run exclusively, including read-only invocations, because
arbitrary Git options can change which resources a command updates.

```csharp
var options = new Masmgr.GitCli.Options.GitRepositoryOptions { MaxConcurrentReads = 2 };
var repo = new GitRepository(path, options);
await repo.Network.FetchAsync(cancellationToken: cancellationToken);
var changes = await repo.Diff.CompareRawAsync(oldSha, newSha, cancellationToken: cancellationToken);
```

- Use the same positive read limit, canonical path and local temporary directory across
  workers. Instances and processes coordinate through file handles in
  `Path.GetTempPath()/Masmgr.GitCliLocks-<user>`. Empty lock files can persist after release.
  Leave them in place while workers run. Main and linked worktrees share a lock.
  For short-lived CI repositories, use a job-specific temporary directory shared
  by all workers in that job. Clean it up only after every worker has exited.
- Separate OS users, machines, different temporary directories, path aliases such as symlinks,
  other Git clients and direct executor calls do not share these guarantees.
  Git's own lock errors can still occur. Never remove Git lock files automatically.
- Compound reads such as `GetSnapshotAsync`, `GetHeadAsync`, `GetHeadCommitAsync`,
  `Commits.ResolveIdAsync`, `Commits.LookupAsync`, `ReadFilesBatchAsync` and the two queries in
  `Diff.CompareAsync` share one read slot per operation.
  Single-file byte and text reads also keep that slot across revision
  resolution and blob retrieval when a path contains a line break.
  A commit and its HEAD lookup share one exclusive lease.
  Archive export also takes an exclusive lease, including when the output is
  outside the worktree. It waits for active readers before creating directories.
  Exports from unrelated repositories to the same file need separate coordination.
  Separate calls such as staging and committing are not a transaction.
  Pin full commit IDs when reading multiple related results.
- Streams hold a read slot until enumeration ends or the enumerator is disposed.
  Finish or dispose a stream before starting a dependent operation. Avoid calling
  back into the same repository from a blob callback, progress sink or tracer.
  Waiting for another operation while holding a slot can deadlock.
- Pass a cancellation token with a deadline to bound both queueing and execution.
  The executor's command timeout starts after admission. A named remote's
  URL lookup and the transfer share one deadline. On cancellation or timeout,
  CliWrap requests graceful termination first and forces termination after one second.
  Cleanup depends on platform support and Git's signal handling.

## Non-UTF-8 files

Set `BlameOptions.ContentEncoding` for source lines or `DiffOptions.PatchEncoding`
for a complete patch. Both default to UTF-8. Use ASCII-compatible encodings such
as Shift_JIS. Blame metadata stays UTF-8. Patch headers and content share a
single decoder, so mixed encodings may still lose characters. Blame and patch
queries disable Git text conversion drivers (`--no-textconv`) to preserve
the original lines.

## Fast Tag/Commit Diff & Batch File Content Retrieval

```csharp
using Masmgr.GitCli.Options;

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

## Large files and memory limits

For a single large file, pass an open file stream to `CopyFileToStreamAsync`.
For many large blobs, use `ProcessBlobsAsync` as shown below. Both keep payload
memory bounded when the destination also streams. `StreamBlobsAsync` buffers
one entire blob per item. Keeping the returned arrays increases memory use.

The default executor reads Git's declared blob size before allocating a result
array. Async reads into that array request at most 64 KiB at a time. Text reads
decode the stream directly and still allocate the full result string. To process
text incrementally, use a BOM-aware `StreamReader` inside a blob callback.

```csharp
var options = new GitRepositoryOptions
{
    MaxBlobSizeBytes = 32L * 1024 * 1024,
    MaxBatchSizeBytes = 128L * 1024 * 1024
};
var repo = new GitRepository(path, options);
```

Both limits default to `null` (unlimited). Zero permits empty payloads.
Negative limits throw `ArgumentOutOfRangeException` during repository creation.
Exceeding a limit throws `InvalidDataException` during the read.

- `MaxBlobSizeBytes` applies to `ReadFileBytes`, `ReadFileText`, `StreamBlobs`
  and both batch dictionaries, including their async versions.
- `MaxBatchSizeBytes` counts the combined payloads in one `ReadFilesBatch` or
  `ReadBlobsBatch` call. Duplicate keys count once. Different paths with the
  same content have independent arrays and count separately.
- Limits measure raw Git payload bytes before decoding. Strings, dictionary
  entries, process memory and simultaneous calls can consume additional memory.
  A custom executor may already have buffered the Git response before validation.
- Streaming copies and `ProcessBlobs` callbacks bypass these limits. The caller
  controls the amount of data retained in memory.

## Raw diffs and blob IDs

For regular files, use a raw diff and a single batch process to read changed content.
Keep the entries when multiple paths may reference the same blob.

```csharp
using System.Linq;
using Masmgr.GitCli.Options;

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
`ExecuteBinaryAsync` and buffer stdout. Both paths hold a read slot while the
consumer processes the output. The built-in executor's timeout includes callback
and iteration time. Custom executors control their own command timeouts.
Observe the callback token and await all reads before returning. An
exception stops processing, and earlier callbacks may already have run.
Prefer a 64-bit host for large batches. On .NET Framework console hosts with
a UTF-8 BOM on redirected stdin, set `Console.InputEncoding = new System.Text.UTF8Encoding(false)`
at application startup to keep the first Git request intact.

Use `repo.Commits.QuerySummariesAsync(new LogOptions { MaxCount = 500 })`
to fetch only IDs, subjects, author names and dates. Load details on demand
with `repo.Commits.LookupAsync(summary.Id.Sha)`.

## Benchmarks

Run from the repository root. The arguments select the number of files and
commits. Use `net10.0` for the modern runtime.

```powershell
dotnet run -c Release -f net48 --project benchmarks/Masmgr.GitCli.Benchmarks -- 1000 1000
dotnet run -c Release -f net48 --project benchmarks/Masmgr.GitCli.Benchmarks -- 5000 50000
```

The harness imports a temporary repository with distinct eight-byte files and
renames every file in the last commit. It checks counts and byte totals, warms
each scenario once and reports the median of three timed runs. Repeat runs on representative
data before drawing conclusions. A relative elapsed time of 100 equals the
corresponding LibGit2Sharp baseline, except for the batch sample which uses up to 20 individual Git reads as its baseline. Command counts cover top-level Git calls.

Where Windows job accounting is available, CPU time and I/O byte deltas include
child processes. I/O includes pipes and cached operations, so use disk tracing
for physical disk traffic. Job peak committed memory is cumulative across the
run. It cannot isolate an individual scenario's peak.

### Large-file benchmark

Run each scenario in a fresh process. The arguments after `--memory` select the
read API, MiB per file and optional number of distinct files. The single-file
modes are `bytes`, `text` and `copy`. The multi-file modes are `paths`, `ids`,
`enum` and `callback`.

```powershell
dotnet run -c Release -f net10.0 --project benchmarks/Masmgr.GitCli.Benchmarks -- --memory bytes 128
dotnet run -c Release -f net48 --project benchmarks/Masmgr.GitCli.Benchmarks -- --memory paths 32 4
```

Each invocation creates a temporary repository of compressible ASCII files
using a fixed-size buffer. It checks the returned length and times one read.
Repeat at least three times and compare medians on the same machine.
`baseline_MiB` is the app working set just before the read. `peak_WS_MiB` is
the lifetime peak working set of the app, including startup and fixture setup.
The separate Windows job metrics can include Git child processes. The streaming
modes discard the output, so these times exclude destination disk writes.
