using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class CloneProgressTests
    {
        [Fact]
        public async Task Clone_ReportsProgressDuringLocalPackTransfer()
        {
            using var temp = new TempDirectory();
            var repoPath = Path.Combine(temp.Path, "main-repo");

            var repo = await TempDirectory.CreateInitializedRepoAsync(repoPath);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(repoPath, "app.txt"), "v1-app");
            File.WriteAllText(Path.Combine(repoPath, "other.txt"), "v1-other");
            await repo.StageAllAsync();
            await repo.CommitAsync("Initial", sig, sig);

            // Progress callback on Clone (--progress) via file:// URI (forces pack transfer)
            var clonePath = Path.Combine(temp.Path, "cloned-progress");
            var progressUpdates = new ConcurrentBag<GitProgress>();
            var progress = new SyncProgress<GitProgress>(p => progressUpdates.Add(p));
            await GitRepository.CloneAsync(new Uri(repoPath).AbsoluteUri, clonePath, new CloneOptions { Progress = progress });
            Assert.NotEmpty(progressUpdates);
        }

        private sealed class SyncProgress<T> : IProgress<T>
        {
            private readonly Action<T> _callback;

            public SyncProgress(Action<T> callback)
            {
                _callback = callback;
            }

            public void Report(T value) => _callback(value);
        }
    }
}
