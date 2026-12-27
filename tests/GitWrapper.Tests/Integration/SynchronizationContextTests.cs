using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class SynchronizationContextTests
    {
        [Fact]
        public void SyncWrappers_DoNotDeadlockUnderSingleThreadedSynchronizationContext()
        {
            using var temp = new TempDirectory();
            var completed = new ManualResetEventSlim(false);
            Exception? captured = null;

            var thread = new Thread(() =>
            {
                var ctx = new SingleThreadedSyncContext();
                SynchronizationContext.SetSynchronizationContext(ctx);
                try
                {
                    var repo = GitRepository.Init(temp.Path, new InitOptions { InitialBranchName = "main" });
                    repo.Config.Set("user.name", "Sync User");
                    repo.Config.Set("user.email", "sync@example.com");
                    repo.Config.Set("commit.gpgsign", "false");

                    File.WriteAllText(Path.Combine(temp.Path, "sync.txt"), "sync test\n");
                    repo.Stage("sync.txt");
                    var commit = repo.Commit("Sync commit", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
                    var status = repo.RetrieveStatus();

                    Assert.NotNull(commit);
                    Assert.False(status.IsDirty);
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
                finally
                {
                    completed.Set();
                }
            });

            thread.IsBackground = true;
            thread.Start();

            Assert.True(completed.Wait(TimeSpan.FromSeconds(15)), "Sync wrapper deadlocked under SynchronizationContext!");
            if (captured != null)
            {
                throw captured;
            }
        }

        private sealed class SingleThreadedSyncContext : SynchronizationContext
        {
            private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();

            public override void Post(SendOrPostCallback d, object? state)
            {
                // Intentionally never pumped to prove SyncRunner does not depend on posting back to the blocked thread.
                _queue.Enqueue((d, state));
            }
        }
    }
}
