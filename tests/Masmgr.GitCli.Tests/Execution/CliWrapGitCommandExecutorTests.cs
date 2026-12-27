using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class CliWrapGitCommandExecutorTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OutputModes_ReturnTheSamePayloadAndTraceOncePerCommand(bool reportProgress)
        {
            var traces = new List<GitCommandTrace>();
            var executor = new CliWrapGitCommandExecutor(commandTracer: traces.Add);
            var request = new GitCommandRequest(new[] { "hash-object", "--stdin" },
                standardInput: "payload\n", progress: reportProgress ? new Progress<GitProgress>() : null);

            var text = await executor.ExecuteAsync(request);
            var binary = await executor.ExecuteBinaryAsync(request);
            using var destination = new MemoryStream();
            var streamed = await executor.ExecuteToStreamAsync(request, destination);

            Assert.True(ObjectId.TryParse(text.StandardOutput.Trim(), out _));
            Assert.Equal(Encoding.UTF8.GetBytes(text.StandardOutput), binary.StandardOutput);
            Assert.Equal(binary.StandardOutput, destination.ToArray());
            Assert.Empty(streamed.StandardOutput);
            Assert.Equal(3, traces.Count);
        }

#if NET48
        [Fact]
        [Trait("Category", "Concurrency")]
        public async Task ParallelShortCommands_CompleteAfterProcessAndPipesFinish()
        {
            // Exercise the executor directly so repository admission does not stagger completion.
            var executor = new CliWrapGitCommandExecutor();
            var request = new GitCommandRequest(new[] { "hash-object", "--stdin" }, standardInput: "parallel\n");
            using var stop = new CancellationTokenSource();
            var workers = new Task[6];
            for (var i = 0; i < workers.Length; i++)
            {
                workers[i] = RunCommandsAsync();
            }

            // A lost continuation can outlive the child process and its command timeout.
            var all = Task.WhenAll(workers);
            var completed = await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(45), stop.Token));
            stop.Cancel();
            Assert.Same(all, completed);
            await all;

            async Task RunCommandsAsync()
            {
                for (var i = 0; i < 8; i++)
                {
                    var result = await executor.ExecuteAsync(request, stop.Token);
                    Assert.True(ObjectId.TryParse(result.StandardOutput.Trim(), out _));
                }
            }
        }

        [Fact]
        public async Task CliWrap_ObservesExitBeforePipeSetupCompletes()
        {
            // Force the short-lived process to signal Exited before CliWrap starts its
            // asynchronous wait. A late subscription would wait forever for a second event.
            var run = Cli.Wrap("git").WithArguments("--version").ExecuteAsync(null, process =>
            {
                process.EnableRaisingEvents = true;
                Assert.True(process.WaitForExit(10000));
                Assert.True(process.HasExited);
            });

            using var watchdog = new CancellationTokenSource();
            var completed = await Task.WhenAny(run.Task, Task.Delay(TimeSpan.FromSeconds(5), watchdog.Token));
            watchdog.Cancel();
            Assert.Same(run.Task, completed);
            Assert.Equal(0, (await run.Task).ExitCode);
        }
#endif

        [Fact]
        public async Task StreamLinesAsync_EnforcesTimeout()
        {
            var executor = new CliWrapGitCommandExecutor(defaultTimeout: TimeSpan.FromMilliseconds(1));
            var request = new GitCommandRequest(new[] { "hash-object", "--stdin" }, standardInput: new string('a', 1024 * 1024));
            await Assert.ThrowsAsync<TimeoutException>(async () =>
            {
                await foreach (var _ in executor.StreamLinesAsync(request)) { }
            });
        }

        [Fact]
        public async Task CliWrapGitCommandExecutor_RespectsCancellationToken()
        {
            var executor = new CliWrapGitCommandExecutor();
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                executor.ExecuteAsync(new GitCommandRequest(new[] { "--version" }), cts.Token));
        }

        [Fact]
        public async Task CliWrapGitCommandExecutor_ThrowsTimeoutExceptionWhenTimedOut()
        {
            var executor = new CliWrapGitCommandExecutor();
            // Request an impossibly short timeout on a command that must spawn a process.
            await Assert.ThrowsAsync<TimeoutException>(() =>
                executor.ExecuteAsync(
                    new GitCommandRequest(
                        new[] { "hash-object", "--stdin" },
                        standardInput: new string('a', 1024 * 64),
                        timeout: TimeSpan.FromMilliseconds(1))));
        }

        [Fact]
        public async Task CliWrapGitCommandExecutor_ExecuteBinaryAsync_ThrowsClassifiedExceptionOnFailure()
        {
            using var temp = new Integration.TempDirectory();
            var executor = new CliWrapGitCommandExecutor();

            await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
                executor.ExecuteBinaryAsync(new GitCommandRequest(new[] { "cat-file", "blob", "HEAD:missing" }, temp.Path)));
        }
    }
}
