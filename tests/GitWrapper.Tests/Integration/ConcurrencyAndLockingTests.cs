using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using GitWrapper.Credentials;
using GitWrapper.Exceptions;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    [Trait("Category", "Concurrency")]
    public class ConcurrencyAndLockingTests
    {
        [Fact]
        public async Task ParallelReads_OnSingleGitRepositoryInstance_AreThreadSafeAndConsistent()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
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

        [Fact]
        public async Task GitAskPassScope_ConcurrentCreationExecutionAndDisposal_HasNoCollisions()
        {
            var scriptPaths = new string[10];

            var tasks = Enumerable.Range(0, 10).Select(async i =>
            {
                var expectedUser = $"user_{i}";
                var expectedPass = $"pass!_{i}&secret";
                var env = new Dictionary<string, string?>();

                using (var scope = GitAskPassScope.Create(expectedUser, expectedPass, env))
                {
                    scriptPaths[i] = scope.ScriptPath;

                    var userOut = await Cli.Wrap(scope.ScriptPath)
                        .WithArguments(args => args.Add("Username for 'https://example.com':"))
                        .WithEnvironmentVariables(env)
                        .ExecuteBufferedAsync();

                    var passOut = await Cli.Wrap(scope.ScriptPath)
                        .WithArguments(args => args.Add("Password for 'https://example.com':"))
                        .WithEnvironmentVariables(env)
                        .ExecuteBufferedAsync();

                    Assert.Equal(expectedUser, userOut.StandardOutput.TrimEnd('\r', '\n'));
                    Assert.Equal(expectedPass, passOut.StandardOutput.TrimEnd('\r', '\n'));
                }
            });

            await Task.WhenAll(tasks);

            // All generated paths must be distinct and cleaned up after disposal
            Assert.Equal(10, scriptPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(scriptPaths, p => Assert.False(File.Exists(p)));
        }

        [Fact]
        public async Task IndexLockFile_ThrowsLockedFileException_AndRecoversAfterRemoval()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

            var filePath = Path.Combine(temp.Path, "hello.txt");
            File.WriteAllText(filePath, "data\n");

            var lockPath = Path.Combine(temp.Path, ".git", "index.lock");
            File.WriteAllText(lockPath, string.Empty);

            try
            {
                await Assert.ThrowsAsync<LockedFileException>(() => repo.StageAsync("hello.txt"));
            }
            finally
            {
                if (File.Exists(lockPath))
                {
                    File.Delete(lockPath);
                }
            }

            // Once lock is removed, staging succeeds normally
            await repo.StageAsync("hello.txt");
            Assert.Contains((await repo.RetrieveStatusAsync()).Added, e => e.FilePath == "hello.txt");
        }
    }
}
