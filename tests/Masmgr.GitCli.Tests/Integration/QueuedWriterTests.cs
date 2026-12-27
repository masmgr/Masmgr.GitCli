using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Options;
using Xunit;
using Xunit.Abstractions;

namespace Masmgr.GitCli.Tests.Integration
{
    [Collection(nameof(ConcurrencyAndLockingTests))]
    [Trait("Category", "Concurrency")]
    public class QueuedWriterTests(ITestOutputHelper output)
    {
        private readonly ConcurrencyTestTrace _trace = new(output);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task LineBreakPath_KeepsQueuedWriterOutsideBlobLookup(bool readText)
        {
            using var temp = new TempDirectory();
            await _trace.InitializeAsync(temp.Path);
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
            var repo = await _trace.InitializeAsync(temp.Path);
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
            var repo = await _trace.InitializeAsync(temp.Path);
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
            await _trace.InitializeAsync(temp.Path);

            // The first show-ref reads HEAD. A second one tests the unborn branch with --quiet.
            var order = await ReadWithQueuedWriteAsync(temp.Path, request => request.IsCommand("show-ref", "--hash"),
                async (reader, token) => Assert.Null(await reader.GetHeadCommitAsync(token)),
                (writer, token) => writer.CommitAsync("initial", options: new CommitOptions { AllowEmptyCommit = true }, cancellationToken: token));

            Assert.Equal(new[] { "show-ref", "symbolic-ref", "show-ref", "write" }, order);
        }

        [Fact]
        public async Task FileStatus_KeepsQueuedWriterOutsideTheTrackedFileCheck()
        {
            using var temp = new TempDirectory();
            var repo = await _trace.InitializeAsync(temp.Path);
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
            var repo = await _trace.InitializeAsync(temp.Path);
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
    }
}
