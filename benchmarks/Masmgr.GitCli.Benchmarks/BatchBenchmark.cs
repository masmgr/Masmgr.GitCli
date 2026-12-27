using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LibGit2Sharp;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Benchmarks
{
    internal static class BatchBenchmark
    {
        private static readonly DiffOptions NoRenames = new() { RenameDetection = Options.RenameDetectionMode.Disabled };
        private static readonly DiffOptions Renames = new() { RenameDetection = Options.RenameDetectionMode.Renames };

        internal static void Run(BenchmarkRunner runner, GitRepository repo, Repository native, int files, int history)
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
            var diff = runner.Measure("LibGit2Sharp diff", files, () =>
            {
                using var delta = native.Diff.Compare<TreeChanges>(parent, tip, new LibGit2Sharp.CompareOptions { Similarity = similarity });
                return delta.Count;
            });
            runner.Measure("raw renames", files, () => repo.Diff.CompareRaw("HEAD~", "HEAD", Renames).Count, diff);
            runner.Measure("raw no renames", files * 2L, () => repo.Diff.CompareRaw("HEAD~", "HEAD", NoRenames).Count);
            var read = runner.Measure("LibGit2Sharp IDs", expected, () => objects.Sum(id =>
            {
                using var stream = native.Lookup<Blob>(id).GetContentStream();
                stream.CopyTo(Stream.Null);
                return stream.Position;
            }));
            runner.Measure("paths", expected, () => repo.Objects.ReadFilesBatch("HEAD", paths).Values.Sum(b => b!.LongLength), read);
            var sample = paths.Take(20).ToArray();
            var sampleBytes = sample.Length * 8L;
            var singles = runner.Measure("individual sample", sampleBytes, () =>
                sample.Sum(path => repo.Objects.ReadFileBytes("HEAD", path)!.LongLength));
            runner.Measure("batch sample", sampleBytes, () =>
                repo.Objects.ReadFilesBatch("HEAD", sample).Values.Sum(b => b!.LongLength), singles);
            runner.Measure("IDs", expected, () => repo.Objects.ReadBlobsBatch(ids).Values.Sum(b => b!.LongLength), read);
            runner.Measure("callback", expected, () => Drain(repo, ids), read);
            runner.Measure("diff + callback", expected, () => Drain(repo, repo.Diff.CompareRaw("HEAD~", "HEAD", Renames).Select(c => c.NewObjectId!).ToArray()));
            runner.Measure("two concurrent batches", expected * 2, () => Task.WhenAll(repo.Objects.ReadBlobsBatchAsync(ids),
                repo.Objects.ReadBlobsBatchAsync(ids)).GetAwaiter().GetResult().Sum(r => r.Values.Sum(b => b!.LongLength)));
            var options = new LogOptions { MaxCount = history };
            runner.Measure("full history", history, () => repo.Commits.QueryBy(options).Count);
            runner.Measure("summaries", history, () => repo.Commits.QuerySummaries(options).Count);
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
    }
}
