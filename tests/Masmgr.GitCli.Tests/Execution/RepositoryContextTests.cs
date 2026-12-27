using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Operations;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Tests.Integration;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class RepositoryContextTests
    {
        [Theory]
        [InlineData(0, 0, 0, "maxConcurrentReads")]
        [InlineData(-1, 0, 0, "maxConcurrentReads")]
        [InlineData(1, -1, 0, "maxBlobSizeBytes")]
        [InlineData(1, 0, -1, "maxBatchSizeBytes")]
        public void RepositorySettings_ValidateLimitsBeforeResolvingGit(
            int reads, long blobBytes, long batchBytes, string parameter)
        {
            using var temp = new TempDirectory();
            var options = new GitRepositoryOptions
            {
                MaxConcurrentReads = reads,
                MaxBlobSizeBytes = blobBytes,
                MaxBatchSizeBytes = batchBytes,
                GitExecutablePath = Path.Combine(temp.Path, "missing-git")
            };

            Assert.Throws<ArgumentOutOfRangeException>(parameter, () => new RepositorySettings(options));
        }

        [Fact]
        public void RepositorySettings_CaptureDefaultTimeoutForTheBuiltInExecutor()
        {
            var timeout = TimeSpan.FromSeconds(10);
            var options = new GitRepositoryOptions { DefaultTimeout = timeout };
            var settings = new RepositorySettings(options);
            options.DefaultTimeout = null;

            Assert.Equal(timeout, Assert.IsType<CliWrapGitCommandExecutor>(settings.Executor).DefaultTimeout);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Init_CancelledWhileWaitingLeavesTheDestinationUntouched(bool bare)
        {
            using var temp = new TempDirectory();
            var path = Path.Combine(temp.Path, "new-repo");
            var recorder = new RecordingGitCommandExecutor();
            var options = new GitRepositoryOptions { CommandExecutor = recorder };
            var location = RepositoryLocation.ForDestination(path, bare);
            var context = GitRepositoryContext.ForRepository(location, new RepositorySettings(options));
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var reader = await context.AcquireReadAsync(stop.Token);

            var pending = GitRepository.InitAsync(path, new InitOptions { IsBare = bare }, options, stop.Token);
            Assert.False(pending.IsCompleted);
            Assert.False(Directory.Exists(path));
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.False(Directory.Exists(path));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task Init_ReopensARepositoryCreatedWhileWaitingForTheWriter()
        {
            using var temp = new TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var options = new GitRepositoryOptions { CommandExecutor = recorder };
            var location = RepositoryLocation.ForDestination(temp.Path, bare: false);
            var context = GitRepositoryContext.ForRepository(location, new RepositorySettings(options));
            var worktree = Path.Combine(temp.Path, "worktree");
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, $".git\nfalse\n{worktree}\n", "", TimeSpan.Zero);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Task<GitRepository> pending;
            using (await context.AcquireExclusiveAsync(deadline.Token))
            {
                pending = GitRepository.InitAsync(temp.Path, repositoryOptions: options, cancellationToken: deadline.Token);
                Assert.False(pending.IsCompleted);
                Directory.CreateDirectory(location.GitDirectory);
                File.WriteAllText(Path.Combine(location.GitDirectory, "HEAD"), "ref: refs/heads/main\n");
            }

            var repo = await pending;
            Assert.Equal(worktree, repo.WorkingDirectory);
            Assert.Collection(recorder.Requests,
                r => Assert.Equal("init", r.CommandName()),
                r => Assert.Equal("rev-parse", r.CommandName()));
        }

        [Fact]
        public async Task ReadLease_RejectsExclusiveCommandsAndNestedUpgrades()
        {
            using var temp = new TempDirectory();
            var context = GitRepositoryContext.ForDiscovery(temp.Path, new RepositorySettings());
            using var read = await context.AcquireReadAsync(default);
            var repo = new GitRepository(read.Context);

            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.ExecuteRawAsync(new[] { "--version" }));
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Config.SetAsync("test.key", "value"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => read.Context.AcquireExclusiveAsync(default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => read.Context.AcquireInitializationAsync(default));
        }

        [Fact]
        public async Task NestedLease_UsesOriginalRepositorySettingsAfterOptionsChange()
        {
            using var temp = new TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var credentials = new UsernamePasswordCredentials("test", "unused");
            var options = new GitRepositoryOptions { CommandExecutor = recorder, DefaultCredentials = credentials };
            var location = RepositoryLocation.ForDestination(temp.Path, bare: false);
            var context = GitRepositoryContext.ForRepository(location, new RepositorySettings(options));
            options.CommandExecutor = new RecordingGitCommandExecutor();
            options.DefaultCredentials = null;

            using var parent = await context.AcquireExclusiveAsync(default);
            using var child = await parent.Context.AcquireReadAsync(default);
            await new GitRepository(child.Context).Network.ListReferencesAsync("origin");

            var request = Assert.Single(recorder.Requests);
            Assert.Same(credentials, request.Credentials);
            Assert.Equal(temp.Path, request.WorkingDirectory);
            Assert.Equal(Path.Combine(temp.Path, ".git"), request.EnvironmentVariables!["GIT_DIR"]);
            Assert.Equal(temp.Path, request.EnvironmentVariables["GIT_WORK_TREE"]);
        }

        [Fact]
        public async Task ReadBudgets_KeepOriginalLimitsAndTrackConsumptionIndependently()
        {
            using var temp = new TempDirectory();
            var options = new GitRepositoryOptions { MaxBlobSizeBytes = 2, MaxBatchSizeBytes = 3 };
            var context = GitRepositoryContext.ForDiscovery(temp.Path, new RepositorySettings(options));
            options.MaxBlobSizeBytes = null;
            options.MaxBatchSizeBytes = null;

            using var read = await context.AcquireReadAsync(default);
            var batch = read.Context.CreateReadBudget(batch: true);
            batch.Reserve(2);
            Assert.Throws<InvalidDataException>(() => batch.Reserve(2));
            read.Context.CreateReadBudget(batch: true).Reserve(2);
            var single = context.CreateReadBudget(batch: false);
            Assert.Throws<InvalidDataException>(() => single.Reserve(3));
            single.Reserve(2);
            single.Reserve(2);
        }

        [Fact]
        public async Task NestedLease_RejectsCommandsAfterParentDisposal()
        {
            using var temp = new TempDirectory();
            var settings = new RepositorySettings(new GitRepositoryOptions { MaxConcurrentReads = 1 });
            var context = GitRepositoryContext.ForDiscovery(temp.Path, settings);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var parent = await context.AcquireExclusiveAsync(deadline.Token);
            using var child = await parent.Context.AcquireReadAsync(deadline.Token);
            var scoped = new MaintenanceOperations(child.Context);
            var version = await scoped.GetGitVersionAsync(deadline.Token);

            parent.Dispose();

            await Assert.ThrowsAsync<ObjectDisposedException>(() => scoped.GetGitVersionAsync(deadline.Token));
            Assert.Equal(version, await new MaintenanceOperations(context).GetGitVersionAsync(deadline.Token));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OutputRead_ReleasesWaitingWriterWhenCallbackFails(bool streaming)
        {
            using var temp = new TempDirectory();
            var recorder = streaming ? new RecordingGitCommandExecutor.Streaming() : new RecordingGitCommandExecutor();
            var options = new GitRepositoryOptions { CommandExecutor = recorder, MaxConcurrentReads = 1 };
            var location = RepositoryLocation.ForDestination(temp.Path, bare: false);
            var context = GitRepositoryContext.ForRepository(location, new RepositorySettings(options));
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Task? write = null;
            var failure = new InvalidDataException("Cannot consume output.");

            var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                context.ReadOutputAsync(new[] { "cat-file", "--batch" }, "HEAD:file\n", (_, token) =>
                {
                    write = context.RunExclusiveAsync(new[] { "config", "test.key", "value" }, cancellationToken: token);
                    Assert.False(write.IsCompleted);
                    Assert.Single(recorder.Requests);
                    throw failure;
                }, deadline.Token));

            Assert.Same(failure, error);
            Assert.NotNull(write);
            await write;
            Assert.Collection(recorder.Requests,
                read => Assert.Equal("cat-file", read.CommandName()),
                update => Assert.Equal("config", update.CommandName()));
        }

        [Fact]
        public async Task GetFileStatus_ChecksForADirectoryOnlyAfterTheWriterFinishes()
        {
            using var temp = new TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var settings = new RepositorySettings(new GitRepositoryOptions { CommandExecutor = recorder });
            var context = GitRepositoryContext.ForDiscovery(temp.Path, settings);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Task<Models.FileStatus> pending;
            using (await context.AcquireExclusiveAsync(deadline.Token))
            {
                pending = new GitRepository(context).GetFileStatusAsync("nested", deadline.Token);
                Assert.False(pending.IsCompleted);
                Directory.CreateDirectory(Path.Combine(temp.Path, "nested"));
            }

            await Assert.ThrowsAsync<ArgumentException>("path", () => pending);
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task ExclusiveLease_BlocksVersionProbeUntilCancellation()
        {
            using var temp = new TempDirectory();
            var context = GitRepositoryContext.ForDiscovery(temp.Path, new RepositorySettings());
            using var lease = await context.AcquireExclusiveAsync(default);
            using var stop = new CancellationTokenSource();

            var queued = new MaintenanceOperations(context).GetGitVersionAsync(stop.Token);
            Assert.False(queued.IsCompleted);
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        }
    }
}
