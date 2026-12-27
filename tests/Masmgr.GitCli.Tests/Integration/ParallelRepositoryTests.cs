using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;
using Xunit.Abstractions;

namespace Masmgr.GitCli.Tests.Integration
{
    [Collection(nameof(ConcurrencyAndLockingTests))]
    [Trait("Category", "Concurrency")]
    public class ParallelRepositoryTests(ITestOutputHelper output)
    {
        private readonly ConcurrencyTestTrace _trace = new(output);

        [Fact]
        public async Task ParallelCommits_ReturnTheirOwnHeadAndLeaveHistoryIntact()
        {
            using var temp = new TempDirectory();
            var first = await _trace.InitializeAsync(temp.Path);
            var second = await _trace.OpenAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var commits = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
            {
                var repo = i % 2 == 0 ? first : second;
                var message = $"commit-{i}";
                var commit = await repo.CommitAsync(message, sig, sig, new CommitOptions { AllowEmptyCommit = true }, timeout.Token);
                Assert.Equal(message, commit.MessageShort);
                return commit.Id;
            }));
            Assert.Equal(8, commits.Distinct().Count());
            Assert.Equal(8, (await first.Commits.QueryByAsync()).Count);
        }

        [Fact]
        public async Task ParallelReads_OnSingleGitRepositoryInstance_AreThreadSafeAndConsistent()
        {
            using var temp = new TempDirectory();
            var repo = await _trace.InitializeAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "alpha\n");
            File.WriteAllText(Path.Combine(temp.Path, "b.txt"), "beta\n");
            await repo.StageAllAsync();
            var c1 = await repo.CommitAsync("C1", sig, sig);
            await repo.Tags.AddAsync("v1.0");

            File.WriteAllText(Path.Combine(temp.Path, "b.txt"), "beta-v2\n");
            await repo.StageAllAsync();
            var c2 = await repo.CommitAsync("C2", sig, sig);
            await repo.Tags.AddAsync("v2.0");

            var tasks = Enumerable.Range(0, 16).Select(async i =>
            {
                switch (i % 4)
                {
                    case 0:
                        var status = await repo.RetrieveStatusAsync();
                        Assert.False(status.IsDirty);
                        break;
                    case 1:
                        var commits = await repo.Commits.QueryByAsync();
                        Assert.Equal(2, commits.Count);
                        Assert.Equal(c2.Id, commits[0].Id);
                        break;
                    case 2:
                        var diff = await repo.Diff.CompareFileNamesAsync("v1.0", "v2.0", new DiffOptions { RenameDetection = RenameDetectionMode.Disabled });
                        Assert.Equal(new[] { "b.txt" }, diff);
                        break;
                    default:
                        var batch = await repo.Objects.ReadFilesBatchAsync("v2.0", new[] { "a.txt", "b.txt" });
                        Assert.Equal(2, batch.Count);
                        Assert.NotNull(batch["a.txt"]);
                        Assert.NotNull(batch["b.txt"]);
                        break;
                }
            });

            await Task.WhenAll(tasks);
        }
    }
}
