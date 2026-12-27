using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class SyncRunnerTests
    {
        [Fact]
        public void BothOverloads_LeaveTheCallersContextBeforeStartingAsyncWork()
        {
            var original = SynchronizationContext.Current;
            var caller = new SynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(caller);
            try
            {
                var completed = false;
                SyncRunner.Run(async () =>
                {
                    Assert.NotSame(caller, SynchronizationContext.Current);
                    await Task.Yield();
                    completed = true;
                });
                Assert.True(completed);
                Assert.Same(caller, SynchronizationContext.Current);

                var value = SyncRunner.Run(async () =>
                {
                    Assert.NotSame(caller, SynchronizationContext.Current);
                    await Task.Yield();
                    return 42;
                });
                Assert.Equal(42, value);
                Assert.Same(caller, SynchronizationContext.Current);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(original);
            }
        }
    }
}
