using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class BlobTests
    {
        [Theory]
        [InlineData(300, 2)]
        [InlineData(2000, 4)]
        public async Task LargePathBatch_PreservesAliasesAndIndependentBuffersUnderOneReadSlot(int count, int expectedCommands)
        {
            using var temp = new TempDirectory();
            var source = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await BatchFixture.ImportAsync(temp.Path, count, 2);
            var paths = (await source.Objects.ListTreeAsync("HEAD")).ToList();
            paths.Add("/" + paths[0]);
            int commands = 0;
            var repo = new GitRepository(temp.Path, new GitRepositoryOptions
            {
                MaxConcurrentReads = 1,
                CommandTracer = _ => commands++
            });
            commands = 0;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var results = await repo.Objects.ReadFilesBatchAsync("HEAD", paths, deadline.Token);
            Assert.Equal(expectedCommands, commands);
            Assert.Equal(paths.Count, results.Count);
            foreach (var path in paths)
            {
                Assert.Equal(path.TrimStart('/').Substring(3), System.Text.Encoding.ASCII.GetString(results[path]!));
            }
            Assert.NotSame(results[paths[0]], results["/" + paths[0]]);

            paths.Add("missing");
            var mixed = await repo.Objects.ReadFilesBatchAsync("HEAD", paths, deadline.Token);
            Assert.Null(mixed["missing"]);
            Assert.Equal(results[paths[0]], mixed[paths[0]]);
        }

        [Fact]
        public async Task BatchOutsideRepository_PreservesGitError()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            Directory.Move(Path.Combine(temp.Path, ".git"), Path.Combine(temp.Path, "saved.git"));
            var ids = new[] { new ObjectId(new string('a', 40)) };
            await Assert.ThrowsAsync<Exceptions.RepositoryNotFoundException>(() => repo.Objects.ReadBlobsBatchAsync(ids));
        }

        [Fact]
        public async Task RawDiff_BlobReadsAndMaintenance_RoundTrip()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            await repo.CommitAsync("base", sig, sig, new CommitOptions { AllowEmptyCommit = true });
            var data = new byte[150000];
            new Random(123).NextBytes(data);
            data[0] = 0;
            File.WriteAllBytes(Path.Combine(temp.Path, "a.bin"), data);
            File.WriteAllBytes(Path.Combine(temp.Path, "b.bin"), Array.Empty<byte>());
            await repo.StageAllAsync();
            var commit = await repo.CommitAsync("second\n\nbody", sig, sig);
            var summary = Assert.Single(repo.Commits.QuerySummaries(new LogOptions { MaxCount = 1 }));
            Assert.Equal("second", summary.Subject);
            Assert.Equal(commit.Id, summary.Id);
            var changes = repo.Diff.CompareRaw("HEAD~", "HEAD");
            Assert.Null(changes[0].OldObjectId);
            var first = changes[0].NewObjectId!;
            var missing = new ObjectId(new string('0', first.Sha.Length));
            var last = changes[1].NewObjectId!;
            var ids = new[] { first, first, missing, last };
            var paths = await repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "a.bin", "b.bin", "missing" });
            Assert.Equal(data, paths["a.bin"]);
            Assert.Empty(paths["b.bin"]!);
            Assert.Null(paths["missing"]);
            var batch = repo.Objects.ReadBlobsBatch(ids);
            Assert.Equal(3, batch.Count);
            Assert.Equal(data, batch[first]);
            Assert.Null(batch[missing]);
            Assert.Empty(batch[last]!);

            Stream? retained = null;
            var visited = new List<ObjectId>();
            repo.Objects.ProcessBlobs(ids, (id, stream) =>
            {
                visited.Add(id);
                if (id == first)
                {
                    retained = stream;
                    Assert.Equal(0, stream!.ReadByte());
                }
                else if (id == last)
                {
                    Assert.Equal(-1, stream!.ReadByte());
                }
                else
                {
                    Assert.Null(stream);
                }
            });
            Assert.False(retained!.CanRead);
            Assert.Equal(ids.Distinct(), visited);
            Assert.Equal(first, repo.Objects.StreamBlobs(ids).First().Key);
            visited.Clear();
            await foreach (var pair in repo.Objects.StreamBlobsAsync(ids))
            {
                visited.Add(pair.Key);
                Assert.Equal(batch[pair.Key], pair.Value);
            }
            Assert.Equal(ids.Distinct(), visited);
            await foreach (var pair in repo.Objects.StreamBlobsAsync(ids))
            {
                Assert.Equal(first, pair.Key);
                break;
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.Objects.ProcessBlobsAsync(ids,
                (_, _, _) => throw new InvalidOperationException("callback")));
            using var stop = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repo.Objects.ProcessBlobsAsync(ids,
                (_, _, _) => { stop.Cancel(); return Task.CompletedTask; }, stop.Token));
            var timed = new GitRepository(temp.Path, new GitRepositoryOptions { DefaultTimeout = TimeSpan.FromSeconds(1) });
            await Assert.ThrowsAsync<TimeoutException>(() => timed.Objects.ProcessBlobsAsync(new[] { last },
                (_, _, token) => Task.Delay(TimeSpan.FromSeconds(4), token)));
            if (repo.Maintenance.GetGitVersion() >= new Version(2, 30))
            {
                repo.Maintenance.RunAuto();
            }
            repo.Maintenance.Repack();
            repo.Maintenance.WriteMultiPackIndex();
        }
    }
}
