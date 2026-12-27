using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using GitWrapper.Credentials;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Options;
using Xunit;
using Xunit.Abstractions;

namespace GitWrapper.Tests.Integration
{
    [Trait("Category", "Concurrency")]
    public class ConcurrencyAndLockingTests(ITestOutputHelper output)
    {
        private readonly ConcurrencyTestTrace _trace = new(output);

        private Task<GitRepository> InitializeAsync(string path) =>
            _trace.RunAsync("initialize test repository", token =>
                TempDirectory.CreateInitializedRepoAsync(path, cancellationToken: token));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task LineBreakPath_KeepsQueuedWriterOutsideBlobLookup(bool readText)
        {
            using var temp = new TempDirectory();
            await InitializeAsync(temp.Path);
            var revision = await _trace.RunAsync("create tree", token => CreateLineBreakTreeAsync(temp.Path, token));

            const string path = "line\nbreak";
            var order = await ReadWithQueuedWriteAsync(temp.Path, queueAfter: request => request.IsCommand("rev-parse", "--verify"), async (reader, token) =>
            {
                if (readText)
                {
                    Assert.Equal("hello", await reader.Objects.ReadFileTextAsync(revision, path, cancellationToken: token));
                }
                else
                {
                    var bytes = await reader.Objects.ReadFileBytesAsync(revision, path, token);
                    Assert.Equal(System.Text.Encoding.UTF8.GetBytes("hello"), bytes);
                }
            }, (writer, token) => writer.Config.SetAsync("test.key", "value", cancellationToken: token));

            Assert.Equal(new[] { "rev-parse", "cat-file", "write" }, order);
        }

        private static async Task<string> CreateLineBreakTreeAsync(string path, CancellationToken token)
        {
            // Write a quoted Git path directly into the tree, even on Windows.
            var git = new CliWrapGitCommandExecutor();
            var blob = await git.ExecuteAsync(new GitCommandRequest(
                new[] { "hash-object", "-w", "--stdin" }, path, "hello"), token);
            var tree = await git.ExecuteAsync(new GitCommandRequest(
                new[] { "mktree" }, path, $"100644 blob {blob.StandardOutput.Trim()}\t\"line\\nbreak\"\n"), token);
            return tree.StandardOutput.Trim();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task HeadLookup_KeepsFirstCommitOutsideUnbornChecks(bool readDetails)
        {
            using var temp = new TempDirectory();
            var repo = await InitializeAsync(temp.Path);
            Models.Commit? committed = null;

            var order = await ReadWithQueuedWriteAsync(temp.Path, queueAfter: request => request.IsCommand("rev-parse", "--verify"), async (reader, token) =>
            {
                var before = readDetails
                    ? (await reader.Commits.LookupAsync("HEAD", token))?.Id
                    : await reader.Commits.ResolveIdAsync("HEAD", token);
                Assert.Null(before);
            }, async (writer, token) =>
            {
                committed = await writer.CommitAsync("initial", options: new CommitOptions { AllowEmptyCommit = true },
                    cancellationToken: token);
            });

            Assert.Equal(new[] { "rev-parse", "symbolic-ref", "show-ref", "write" }, order);
            Assert.NotNull(committed);
            var head = await _trace.RunAsync("verify commit", token => repo.Commits.LookupAsync("HEAD", token));
            Assert.Equal(committed.Id, head!.Id);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ImplicitHistory_KeepsTheReadLeaseFromHeadThroughLog(bool stream)
        {
            using var temp = new TempDirectory();
            var repo = await InitializeAsync(temp.Path);
            var initial = await repo.CommitAsync("initial", options: new CommitOptions { AllowEmptyCommit = true });

            var order = await ReadWithQueuedWriteAsync(temp.Path, request => request.IsCommand("show-ref", "--hash"),
                async (reader, token) =>
                {
                    if (stream)
                    {
                        await using var history = reader.Commits.StreamAsync(cancellationToken: token).GetAsyncEnumerator(token);
                        Assert.True(await history.MoveNextAsync());
                        Assert.Equal(initial.Id, history.Current.Id);
                        Assert.False(await history.MoveNextAsync());
                    }
                    else
                    {
                        var history = await reader.Commits.QueryByAsync(cancellationToken: token);
                        Assert.Equal(initial.Id, Assert.Single(history).Id);
                    }
                }, (writer, token) => writer.CommitAsync("next", options: new CommitOptions { AllowEmptyCommit = true }, cancellationToken: token));

            Assert.Equal(new[] { "show-ref", "log", "write" }, order);
        }

        [Fact]
        public async Task HeadCommit_KeepsQueuedWriterOutsideBothShowRefQueries()
        {
            using var temp = new TempDirectory();
            await InitializeAsync(temp.Path);

            // The first show-ref reads HEAD. A second one tests the unborn branch with --quiet.
            var order = await ReadWithQueuedWriteAsync(temp.Path, request => request.IsCommand("show-ref", "--hash"),
                async (reader, token) => Assert.Null(await reader.GetHeadCommitAsync(token)),
                (writer, token) => writer.CommitAsync("initial", options: new CommitOptions { AllowEmptyCommit = true }, cancellationToken: token));

            Assert.Equal(new[] { "show-ref", "symbolic-ref", "show-ref", "write" }, order);
        }

        [Fact]
        public async Task Archive_WaitsForReadersBeforeCreatingTheOutputDirectory()
        {
            using var temp = new TempDirectory();
            var repo = await InitializeAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var writer = await _trace.OpenAsync(temp.Path);
            var directory = Path.Combine(temp.Path, "dist");
            var output = Path.Combine(directory, "source.zip");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await using (var log = repo.Commits.StreamAsync(cancellationToken: deadline.Token).GetAsyncEnumerator())
            {
                Assert.True(await log.MoveNextAsync());
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                var queued = writer.Objects.ExportArchiveAsync("HEAD", output, cancellationToken: stop.Token);
                Assert.False(Directory.Exists(directory));
                stop.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
                Assert.False(Directory.Exists(directory));
            }

            await writer.Objects.ExportArchiveAsync("HEAD", output, cancellationToken: deadline.Token);
            Assert.True(File.Exists(output));
        }

        [Fact]
        public async Task FileStatus_KeepsQueuedWriterOutsideTheTrackedFileCheck()
        {
            using var temp = new TempDirectory();
            var repo = await InitializeAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, "a[1].txt"), "tracked");
            await repo.StageAllAsync();
            await repo.CommitAsync("base");

            var order = await ReadWithQueuedWriteAsync(temp.Path, queueAfter: request => request.CommandName() == "status", async (reader, token) =>
            {
                Assert.Equal(Models.FileStatus.Unaltered, await reader.GetFileStatusAsync("a[1].txt", token));
            }, (writer, token) => writer.Config.SetAsync("test.key", "value", cancellationToken: token));

            Assert.Equal(new[] { "status", "ls-files", "write" }, order);
        }

        public enum SnapshotHead { Attached, Unborn, Detached }

        [Theory]
        [InlineData(SnapshotHead.Attached, false)]
        [InlineData(SnapshotHead.Unborn, false)]
        [InlineData(SnapshotHead.Detached, false)]
        [InlineData(SnapshotHead.Unborn, true)]
        public async Task Snapshot_KeepsQueuedWriterOutsideTheEntireRefresh(SnapshotHead head, bool queueAfterStatus)
        {
            using var temp = new TempDirectory();
            var repo = await InitializeAsync(temp.Path);
            Models.Commit? commit = null;
            if (head != SnapshotHead.Unborn)
            {
                commit = await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
                if (head == SnapshotHead.Detached)
                {
                    await repo.CheckoutAsync(commit.Sha);
                }
            }

            bool QueueAfter(GitCommandRequest request) => queueAfterStatus
                ? request.CommandName() == "status"
                : request.IsCommand("rev-parse", "--show-toplevel");

            var order = await ReadWithQueuedWriteAsync(temp.Path, QueueAfter, async (reader, token) =>
            {
                var snapshot = await reader.GetSnapshotAsync(cancellationToken: token);
                Assert.Equal(head == SnapshotHead.Unborn, snapshot.Info.IsHeadUnborn);
                Assert.Equal(head == SnapshotHead.Detached, snapshot.Info.IsHeadDetached);
                Assert.Equal(commit?.Id, snapshot.Head!.TipId);
                Assert.Equal("Test User", snapshot.DefaultSignature!.Name);
            }, (writer, token) => writer.Config.SetAsync("user.name", "After refresh", cancellationToken: token));

            var expected = head == SnapshotHead.Unborn
                ? new[] { "rev-parse", "symbolic-ref", "show-ref", "status", "config", "write" }
                : new[] { "rev-parse", "symbolic-ref", "status", "config", "write" };
            Assert.Equal(expected, order);
            var name = await _trace.RunAsync("verify configuration", token => repo.Config.GetAsync("user.name", cancellationToken: token));
            Assert.Equal("After refresh", name);
        }

        private async Task<string[]> ReadWithQueuedWriteAsync(string path, Func<GitCommandRequest, bool> queueAfter,
            Func<GitRepository, CancellationToken, Task> read, Func<GitRepository, CancellationToken, Task> write)
        {
            var reads = new ObservedGitCommandExecutor(_trace, "reader");
            var writes = new ObservedGitCommandExecutor(_trace, "writer");
            var reader = await _trace.OpenAsync(path, new GitRepositoryOptions { MaxConcurrentReads = 1, CommandExecutor = reads }, "reader");
            var writer = await _trace.OpenAsync(path, new GitRepositoryOptions { MaxConcurrentReads = 1, CommandExecutor = writes }, "writer");
            var order = new ConcurrentQueue<string>();

            return await _trace.RunAsync("read with queued write", async token =>
            {
                Task? pending = null;
                reads.Completed = request =>
                {
                    order.Enqueue(request.CommandName());
                    if (pending == null && queueAfter(request))
                    {
                        _trace.Record("Queuing writer while the reader holds its lease");
                        pending = write(writer, token);
                    }
                    if (pending != null)
                    {
                        Assert.False(pending.IsCompleted);
                    }
                };
                writes.Starting = _ =>
                {
                    _trace.Completed("writer lease acquisition");
                    order.Enqueue("write");
                    writes.Starting = null;
                };

                try
                {
                    await read(reader, token);
                    _trace.Completed("read and lease release");
                    Assert.NotNull(pending);
                }
                finally
                {
                    // Never wait for a writer while the reader still owns its slot.
                    if (pending != null)
                    {
                        await pending;
                        _trace.Completed("write and lease release");
                    }
                }
                return order.ToArray();
            });
        }

        [Fact]
        public async Task RepositoryQueries_ShareReadSlotsWithActiveHistoryStream()
        {
            using var temp = new TempDirectory();
            var source = await InitializeAsync(temp.Path);
            var commit = await source.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var options = new GitRepositoryOptions { MaxConcurrentReads = 2 };
            var reader = await _trace.OpenAsync(temp.Path, options);
            var other = await _trace.OpenAsync(temp.Path, options);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var token = deadline.Token;
            await using var log = reader.Commits.StreamAsync(cancellationToken: token).GetAsyncEnumerator();
            Assert.True(await log.MoveNextAsync());

            Assert.Equal("main", await other.GetCurrentBranchNameAsync(token));
            Assert.Equal(commit.Id, (await other.GetHeadAsync(token))!.TipId);
            Assert.Equal("Test User", (await other.GetSnapshotAsync(cancellationToken: token)).DefaultSignature!.Name);
            Assert.Equal("Test User", await other.Config.GetAsync("user.name", cancellationToken: token));
        }

        [Fact]
        public async Task SharedReaderLimit_CoversBlobStreamsAndCancelledWaits()
        {
            using var temp = new TempDirectory();
            var source = await InitializeAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            await source.CommitAsync("base", sig, sig, new CommitOptions { AllowEmptyCommit = true });
            File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "value");
            await source.StageAllAsync();
            await source.CommitAsync("next", sig, sig);
            var blob = Assert.Single(await source.Diff.CompareRawAsync("HEAD~", "HEAD")).NewObjectId!;
            var options = new GitRepositoryOptions { MaxConcurrentReads = 2 };
            var a = await _trace.OpenAsync(temp.Path, options);
            var b = await _trace.OpenAsync(Path.Combine(temp.Path, ".git"), options);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var first = a.Objects.StreamBlobsAsync(new[] { blob }, deadline.Token).GetAsyncEnumerator();
            var second = b.Objects.StreamBlobsAsync(new[] { blob }, deadline.Token).GetAsyncEnumerator();
            try
            {
                Assert.True(await first.MoveNextAsync());
                Assert.True(await second.MoveNextAsync());
                using var stop = new CancellationTokenSource();
                var queued = b.Objects.ReadFileBytesAsync("HEAD", "a.txt", stop.Token);
                Assert.False(queued.IsCompleted);
                using var waiting = new CancellationTokenSource();
                var behind = a.Objects.ReadFileBytesAsync("HEAD", "a.txt", waiting.Token);
                Assert.False(behind.IsCompleted);
                waiting.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => behind);
                stop.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            }
            finally
            {
                await first.DisposeAsync();
                await second.DisposeAsync();
            }
            Assert.Equal("value", await a.Objects.ReadFileTextAsync("HEAD", "a.txt", cancellationToken: deadline.Token));
        }

        [Fact]
        public async Task ActiveLogStream_BlocksFetchAcrossInstancesUntilDisposed()
        {
            using var source = new TempDirectory();
            using var target = new TempDirectory();
            var origin = await InitializeAsync(source.Path);
            var sig = TempDirectory.DefaultSignature;
            var empty = new CommitOptions { AllowEmptyCommit = true };
            await origin.CommitAsync("base", sig, sig, empty);
            var repo = await GitRepository.CloneAsync(source.Path, target.Path, new CloneOptions { IsBare = true });
            var other = await _trace.OpenAsync(target.Path);
            var next = await origin.CommitAsync("next", sig, sig, empty);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var log = repo.Commits.StreamAsync(cancellationToken: timeout.Token).GetAsyncEnumerator();
            Task fetch;
            try
            {
                Assert.True(await log.MoveNextAsync());
                fetch = other.Network.FetchAsync(options: new FetchOptions { RefSpecs = new[] { "+refs/heads/*:refs/heads/*" } },
                    cancellationToken: timeout.Token);
                Assert.False(fetch.IsCompleted);
                using var stop = new CancellationTokenSource();
                var queued = repo.Diff.CompareRawAsync("HEAD", "HEAD", cancellationToken: stop.Token);
                Assert.False(queued.IsCompleted);
                stop.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            }
            finally
            {
                await log.DisposeAsync();
            }
            await fetch;
            Assert.Equal(next.Id, await repo.Commits.ResolveIdAsync("HEAD", timeout.Token));
            Assert.True((await repo.Maintenance.FsckAsync(cancellationToken: timeout.Token)).IsHealthy);
        }

        [Fact]
        public async Task ParallelCommits_ReturnTheirOwnHeadAndLeaveHistoryIntact()
        {
            using var temp = new TempDirectory();
            var first = await InitializeAsync(temp.Path);
            var second = await _trace.OpenAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var commits = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
            {
                var repo = i % 2 == 0 ? first : second;
                var message = $"commit-{i}";
                var commit = await repo.CommitAsync(message, sig, sig, new CommitOptions { AllowEmptyCommit = true }, timeout.Token);
                Assert.Equal(message, commit.MessageShort);
                return commit.Id;
            }));
            Assert.Equal(8, commits.Distinct().Count());
            Assert.Equal(8, (await first.Commits.QueryByAsync()).Count);
        }

        [Fact]
        public async Task ParallelReads_OnSingleGitRepositoryInstance_AreThreadSafeAndConsistent()
        {
            using var temp = new TempDirectory();
            var repo = await InitializeAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "alpha\n");
            File.WriteAllText(Path.Combine(temp.Path, "b.txt"), "beta\n");
            await repo.StageAllAsync();
            var c1 = await repo.CommitAsync("C1", sig, sig);
            await repo.Tags.AddAsync("v1.0");

            File.WriteAllText(Path.Combine(temp.Path, "b.txt"), "beta-v2\n");
            await repo.StageAllAsync();
            var c2 = await repo.CommitAsync("C2", sig, sig);
            await repo.Tags.AddAsync("v2.0");

            var tasks = Enumerable.Range(0, 16).Select(async i =>
            {
                switch (i % 4)
                {
                    case 0:
                        var status = await repo.RetrieveStatusAsync();
                        Assert.False(status.IsDirty);
                        break;
                    case 1:
                        var commits = await repo.Commits.QueryByAsync();
                        Assert.Equal(2, commits.Count);
                        Assert.Equal(c2.Id, commits[0].Id);
                        break;
                    case 2:
                        var diff = await repo.Diff.CompareFileNamesAsync("v1.0", "v2.0", new DiffOptions { RenameDetection = RenameDetectionMode.Disabled });
                        Assert.Equal(new[] { "b.txt" }, diff);
                        break;
                    default:
                        var batch = await repo.Objects.ReadFilesBatchAsync("v2.0", new[] { "a.txt", "b.txt" });
                        Assert.Equal(2, batch.Count);
                        Assert.NotNull(batch["a.txt"]);
                        Assert.NotNull(batch["b.txt"]);
                        break;
                }
            });

            await Task.WhenAll(tasks);
        }

        [Fact]
        public async Task GitAskPassScope_ConcurrentCreationExecutionAndDisposal_HasNoCollisions()
        {
            var scriptPaths = new string[10];

            var tasks = Enumerable.Range(0, 10).Select(async i =>
            {
                var expectedUser = $"user_{i}";
                var expectedPass = $"pass!_{i}&secret";
                var env = new Dictionary<string, string?>();

                using (var scope = GitAskPassScope.Create(expectedUser, expectedPass, env))
                {
                    scriptPaths[i] = scope.ScriptPath;

                    var userOut = await Cli.Wrap(scope.ScriptPath)
                        .WithArguments(args => args.Add("Username for 'https://example.com':"))
                        .WithEnvironmentVariables(env)
                        .ExecuteBufferedAsync();

                    var passOut = await Cli.Wrap(scope.ScriptPath)
                        .WithArguments(args => args.Add("Password for 'https://example.com':"))
                        .WithEnvironmentVariables(env)
                        .ExecuteBufferedAsync();

                    Assert.Equal(expectedUser, userOut.StandardOutput.TrimEnd('\r', '\n'));
                    Assert.Equal(expectedPass, passOut.StandardOutput.TrimEnd('\r', '\n'));
                }
            });

            await Task.WhenAll(tasks);

            // All generated paths must be distinct and cleaned up after disposal
            Assert.Equal(10, scriptPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(scriptPaths, p => Assert.False(File.Exists(p)));
        }

        [Fact]
        public async Task IndexLockFile_ThrowsLockedFileException_AndRecoversAfterRemoval()
        {
            using var temp = new TempDirectory();
            var repo = await InitializeAsync(temp.Path);

            var filePath = Path.Combine(temp.Path, "hello.txt");
            File.WriteAllText(filePath, "data\n");

            var lockPath = Path.Combine(temp.Path, ".git", "index.lock");
            File.WriteAllText(lockPath, string.Empty);

            try
            {
                await Assert.ThrowsAsync<LockedFileException>(() => repo.StageAsync("hello.txt"));
            }
            finally
            {
                if (File.Exists(lockPath))
                {
                    File.Delete(lockPath);
                }
            }

            // Once lock is removed, staging succeeds normally
            await repo.StageAsync("hello.txt");
            Assert.Contains((await repo.RetrieveStatusAsync()).Added, e => e.FilePath == "hello.txt");
        }
    }
}
