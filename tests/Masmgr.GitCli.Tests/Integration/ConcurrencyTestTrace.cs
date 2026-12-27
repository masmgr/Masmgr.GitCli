using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit.Abstractions;

namespace Masmgr.GitCli.Tests.Integration
{
    // Each test has one timeline, but setup and the operation under test have independent deadlines.
    internal sealed class ConcurrencyTestTrace(ITestOutputHelper output)
    {
        private readonly Stopwatch _elapsed = Stopwatch.StartNew();
        private readonly object _sync = new();
        private string _lastCompleted = "none";

        internal void Record(string message)
        {
            lock (_sync)
            {
                output.WriteLine($"{_elapsed.Elapsed} {message}");
            }
        }

        internal void Completed(string step)
        {
            lock (_sync)
            {
                _lastCompleted = $"{step} at {_elapsed.Elapsed}";
                output.WriteLine($"{_elapsed.Elapsed} Completed {step}");
            }
        }

        internal Task<GitRepository> InitializeAsync(string path) =>
            RunAsync("initialize test repository", token =>
                TempDirectory.CreateInitializedRepoAsync(path, cancellationToken: token));

        internal Task<GitRepository> OpenAsync(string path, GitRepositoryOptions? options = null, string role = "repository") =>
            RunAsync($"open {role}", token => GitRepository.OpenFromAsync(path, options, token));

        internal async Task<T> RunAsync<T>(string step, Func<CancellationToken, Task<T>> run, int timeoutSeconds = 20)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            Record($"Starting {step}");
            try
            {
                var result = await run(deadline.Token);
                deadline.Token.ThrowIfCancellationRequested();
                Completed(step);
                return result;
            }
            catch (Exception error) when (error is TimeoutException ||
                (error is OperationCanceledException && deadline.IsCancellationRequested))
            {
                lock (_sync)
                {
                    var message = $"Timed out during {step} at {_elapsed.Elapsed}. Last completed step was {_lastCompleted}.";
                    output.WriteLine(message);
                    throw new TimeoutException(message, error);
                }
            }
        }
    }
}
