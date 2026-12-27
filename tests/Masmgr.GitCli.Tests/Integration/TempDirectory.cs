using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Tests.Integration
{
    internal sealed class TempDirectory : IDisposable
    {
        public string Path { get; }

        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "Masmgr.GitCliTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public static async Task<GitRepository> CreateInitializedRepoAsync(
            string dirPath, string initialBranch = "main", CancellationToken cancellationToken = default)
        {
            var repo = await GitRepository.InitAsync(dirPath, new InitOptions { InitialBranchName = initialBranch }, cancellationToken: cancellationToken);
            await repo.Config.SetAsync("user.name", "Test User", cancellationToken: cancellationToken);
            await repo.Config.SetAsync("user.email", "test@example.com", cancellationToken: cancellationToken);
            await repo.Config.SetAsync("commit.gpgsign", "false", cancellationToken: cancellationToken);
            return repo;
        }

        public static Signature DefaultSignature =>
            new Signature("Test User", "test@example.com", new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.FromHours(9)));

        public void Dispose()
        {
            try
            {
                if (!Directory.Exists(Path))
                {
                    return;
                }

                // Clear read-only attributes on .git/objects files on Windows before deletion.
                foreach (var file in Directory.GetFiles(Path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(Path, recursive: true);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }
}
