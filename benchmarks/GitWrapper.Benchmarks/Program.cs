using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Options;
using GitWrapper.Tests.Integration;
using LibGit2Sharp;

namespace GitWrapper.Benchmarks
{
    internal static class Program
    {
        private static int _commands;
        private static readonly DiffOptions NoRenames = new() { RenameDetection = Options.RenameDetectionMode.Disabled };
        private static readonly DiffOptions Renames = new() { RenameDetection = Options.RenameDetectionMode.Renames };

        private static async Task Main(string[] args)
        {
#if NET48
            // Framework Process.StandardInput inherits the console preamble even for raw pipes.
            Console.InputEncoding = new System.Text.UTF8Encoding(false);
#endif
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            try
            {
                var repo = GitRepository.Init(path, new InitOptions { InitialBranchName = "main" },
                    new GitRepositoryOptions { CommandTracer = _ => Interlocked.Increment(ref _commands) });
                if (args.Length > 0 && args[0] == "--memory")
                {
                    LargeFileBenchmark.Run(repo, path, args);
                    return;
                }

                var files = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 1000;
                var history = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 1000;
                await BatchFixture.ImportAsync(path, files, history).ConfigureAwait(false);
                using var native = new Repository(path);
                Console.WriteLine(FormattableString.Invariant($"files={files} commits={history} bits={IntPtr.Size * 8}"));
                Run(repo, native, files, history);
            }
            finally
            {
                foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                Directory.Delete(path, true);
            }
        }

        private static void Run(GitRepository repo, Repository native, int files, int history)
        {
            var tip = native.Head.Tip.Tree;
            var parent = native.Head.Tip.Parents.Single().Tree;
            var changes = repo.Diff.CompareRaw("HEAD~", "HEAD", Renames);
            var ids = changes.Select(c => c.NewObjectId!).ToArray();
            var paths = changes.Select(c => c.Path).ToArray();
            var objects = ids.Select(id => new ObjectId(id.Sha)).ToArray();
            var expected = files * 8L;
            var similarity = SimilarityOptions.Renames;
            similarity.RenameLimit = files + 1;
            var diff = Measure("LibGit2Sharp diff", files, () =>
            {
                using var delta = native.Diff.Compare<TreeChanges>(parent, tip, new LibGit2Sharp.CompareOptions { Similarity = similarity });
                return delta.Count;
            });
            Measure("raw renames", files, () => repo.Diff.CompareRaw("HEAD~", "HEAD", Renames).Count, diff);
            Measure("raw no renames", files * 2L, () => repo.Diff.CompareRaw("HEAD~", "HEAD", NoRenames).Count);
            var read = Measure("LibGit2Sharp IDs", expected, () => objects.Sum(id =>
            {
                using var stream = native.Lookup<Blob>(id).GetContentStream();
                stream.CopyTo(Stream.Null);
                return stream.Position;
            }));
            Measure("paths", expected, () => repo.Objects.ReadFilesBatch("HEAD", paths).Values.Sum(b => b!.LongLength), read);
            var sample = paths.Take(20).ToArray();
            var sampleBytes = sample.Length * 8L;
            var singles = Measure("individual sample", sampleBytes, () =>
                sample.Sum(path => repo.Objects.ReadFileBytes("HEAD", path)!.LongLength));
            Measure("batch sample", sampleBytes, () =>
                repo.Objects.ReadFilesBatch("HEAD", sample).Values.Sum(b => b!.LongLength), singles);
            Measure("IDs", expected, () => repo.Objects.ReadBlobsBatch(ids).Values.Sum(b => b!.LongLength), read);
            Measure("callback", expected, () => Drain(repo, ids), read);
            Measure("diff + callback", expected, () => Drain(repo, repo.Diff.CompareRaw("HEAD~", "HEAD", Renames).Select(c => c.NewObjectId!).ToArray()));
            Measure("two concurrent batches", expected * 2, () => Task.WhenAll(repo.Objects.ReadBlobsBatchAsync(ids),
                repo.Objects.ReadBlobsBatchAsync(ids)).GetAwaiter().GetResult().Sum(r => r.Values.Sum(b => b!.LongLength)));
            var options = new LogOptions { MaxCount = history };
            Measure("full history", history, () => repo.Commits.QueryBy(options).Count);
            Measure("summaries", history, () => repo.Commits.QuerySummaries(options).Count);
        }

        private static long Drain(GitRepository repo, Models.ObjectId[] ids)
        {
            long bytes = 0;
            var buffer = new byte[32768];
            repo.Objects.ProcessBlobs(ids, (_, stream) =>
            {
                int read;
                while ((read = stream!.Read(buffer, 0, buffer.Length)) > 0)
                {
                    bytes += read;
                }
            });
            return bytes;
        }

        private static double Measure(string name, long expected, Func<long> action, double? baseline = null)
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
