using System;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Operations;
using GitWrapper.Tests.Integration;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class RepositoryContextTests
    {
        [Fact]
        public async Task ReadLease_RejectsExclusiveCommandsAndNestedUpgrades()
        {
            using var temp = new TempDirectory();
            var context = new GitRepositoryContext(temp.Path, new CliWrapGitCommandExecutor(), null);
            using var read = await context.AcquireReadAsync(default);
            var repo = new GitRepository(read.Context);

            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.ExecuteRawAsync(new[] { "--version" }));
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Config.SetAsync("test.key", "value"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => read.Context.AcquireExclusiveAsync(default));
        }

        [Fact]
        public async Task NestedLease_RejectsCommandsAfterParentDisposal()
        {
            using var temp = new TempDirectory();
            var context = new GitRepositoryContext(temp.Path, new CliWrapGitCommandExecutor(), null, maxConcurrentReads: 1);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var parent = await context.AcquireExclusiveAsync(deadline.Token);
            using var child = await parent.Context.AcquireReadAsync(deadline.Token);
            var scoped = new MaintenanceOperations(child.Context);
            var version = await scoped.GetGitVersionAsync(deadline.Token);

            parent.Dispose();

            await Assert.ThrowsAsync<ObjectDisposedException>(() => scoped.GetGitVersionAsync(deadline.Token));
            Assert.Equal(version, await new MaintenanceOperations(context).GetGitVersionAsync(deadline.Token));
        }

        [Fact]
        public async Task ExclusiveLease_BlocksVersionProbeUntilCancellation()
        {
            using var temp = new TempDirectory();
            var context = new GitRepositoryContext(temp.Path, new CliWrapGitCommandExecutor(), null);
            using var lease = await context.AcquireExclusiveAsync(default);
            using var stop = new CancellationTokenSource();

            var queued = new MaintenanceOperations(context).GetGitVersionAsync(stop.Token);
            Assert.False(queued.IsCompleted);
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        }
    }
}
