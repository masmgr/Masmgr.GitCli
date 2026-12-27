using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    // Avoid competing with other process-heavy tests in this test host.
    [CollectionDefinition(nameof(SynchronizationContextTests), DisableParallelization = true)]
    public class SynchronizationContextTestGroup { }

    [Collection(nameof(SynchronizationContextTests))]
    public class SynchronizationContextTests
    {
        [Fact]
        public async Task SyncWrappers_DoNotDeadlockUnderSingleThreadedSynchronizationContext()
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var context = new SingleThreadedSyncContext();
            var thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(context);
                try
                {
                    RunGitWorkflow(context);
                    completion.SetResult(true);
                }
                catch (Exception ex)
                {
                    completion.SetException(ex);
                }
            })
            {
                IsBackground = true
            };

            thread.Start();
            using var timeout = new CancellationTokenSource();
            var delay = Task.Delay(TimeSpan.FromMinutes(1), timeout.Token);
            var finished = await Task.WhenAny(completion.Task, delay);
            timeout.Cancel();
            Assert.True(finished == completion.Task, $"Git workflow timed out during {context.Step}.");
            await completion.Task;
            Assert.True(context.FirstPost == null, $"Sync wrapper posted to the blocked caller during {context.FirstPost}.");
        }

        private static void RunGitWorkflow(SingleThreadedSyncContext context)
        {
            using var temp = new TempDirectory();
            context.Step = "init";
            var repo = GitRepository.Init(temp.Path, new InitOptions { InitialBranchName = "main" });
            context.Step = "config";
            repo.Config.Set("user.name", "Sync User");
            repo.Config.Set("user.email", "sync@example.com");
            repo.Config.Set("commit.gpgsign", "false");

            context.Step = "stage";
            File.WriteAllText(Path.Combine(temp.Path, "sync.txt"), "sync test\n");
            repo.Stage("sync.txt");
            context.Step = "commit";
            var commit = repo.Commit("Sync commit", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            Assert.NotNull(commit);
            context.Step = "status";
            Assert.False(repo.RetrieveStatus().IsDirty);
            context.Step = "cleanup";
        }

        private sealed class SingleThreadedSyncContext : SynchronizationContext
        {
            public volatile string Step = "starting worker";
            private string? _firstPost;
            public string? FirstPost => Volatile.Read(ref _firstPost);

            public override void Post(SendOrPostCallback d, object? state)
            {
                // The caller never pumps messages. Record violations and let the pool
                // finish the callback so a regression cannot strand the test thread.
                Interlocked.CompareExchange(ref _firstPost, Step, null);
                base.Post(d, state);
            }
        }
    }
}
