using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Benchmarks
{
    internal sealed class BenchmarkRunner
    {
        private int _commands;

        internal void CountCommand(GitCommandTrace _) => Interlocked.Increment(ref _commands);

        internal double Measure(string name, long expected, Func<long> action, double? baseline = null)
        {
            long result = action();
            if (result != expected)
            {
                throw new InvalidDataException(FormattableString.Invariant($"{name}: expected {expected}, got {result}"));
            }
            const int repetitions = 3;
            var samples = new (double Elapsed, int Commands, string Metrics)[repetitions];
            for (int i = 0; i < samples.Length; i++)
            {
                _commands = 0;
                var before = JobMetrics.Snapshot();
                var timer = Stopwatch.StartNew();
                result = action();
                timer.Stop();
                if (result != expected)
                {
                    throw new InvalidDataException(name);
                }
                samples[i] = (timer.Elapsed.TotalMilliseconds, _commands, JobMetrics.Delta(before));
            }
            var median = samples.OrderBy(sample => sample.Elapsed).ElementAt(repetitions / 2);
            var elapsed = median.Elapsed;
            var relative = baseline.HasValue ? (100 * elapsed / baseline.Value).ToString("F1", CultureInfo.InvariantCulture) : "-";
            Console.WriteLine(FormattableString.Invariant($"{name,-24} ms={elapsed,9:F2} commands={median.Commands} relative={relative} {median.Metrics}"));
            return elapsed;
        }
    }
}
