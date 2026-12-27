using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class ArchiveExportTests
    {
        [Fact]
        public async Task ZipArchive_RestrictsPathsAndAddsPrefix()
        {
            using var temp = new TempDirectory();
            var repoPath = Path.Combine(temp.Path, "main-repo");

            var zipPath = Path.Combine(temp.Path, "export", "release.zip");

            var repo = await TempDirectory.CreateInitializedRepoAsync(repoPath);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(repoPath, "app.txt"), "v1-app");
            File.WriteAllText(Path.Combine(repoPath, "other.txt"), "v1-other");
            await repo.StageAllAsync();
            await repo.CommitAsync("Initial", sig, sig);
            await repo.Tags.AddAsync("v1.0");

            await repo.Objects.ExportArchiveAsync("v1.0", zipPath, new ArchiveOptions
            {
                Format = ArchiveFormat.Zip,
                Prefix = "pkg/",
                PathSpec = new[] { "app.txt" }
            });

            Assert.True(File.Exists(zipPath));
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var entry = zip.Entries.Single(e => e.FullName.Length > 0 && e.FullName[e.FullName.Length - 1] != '/');
                Assert.Equal("pkg/app.txt", entry.FullName);
                using var reader = new StreamReader(entry.Open());
                Assert.Equal("v1-app", reader.ReadToEnd());
            }
        }
    }
}
