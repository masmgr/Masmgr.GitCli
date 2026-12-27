using System;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class FileContentTests
    {
        [Fact]
        public async Task BatchReads_KeepLineBreaksInPathsAndRejectThemInRevisions()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

            File.WriteAllText(Path.Combine(temp.Path, "topic"), "content");
            await repo.StageAllAsync();
            await repo.CommitAsync("add topic");

            var files = await repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "missing\nHEAD:topic", "absent", "topic" });
            Assert.Null(files["missing\nHEAD:topic"]);
            Assert.Null(files["absent"]);
            Assert.NotNull(files["topic"]);
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ReadFilesBatchAsync("HEAD\nHEAD", new[] { "topic" }));
        }

        [Fact]
        public async Task CopyFileToStream_PreservesBinaryContentAndReportsMissingFiles()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var binaryPayload = new byte[] { 0x00, 0xFF, 0x0A, 0x0D, 0x7F, 0x42, 0x00 };
            File.WriteAllBytes(Path.Combine(temp.Path, "blob.bin"), binaryPayload);
            await repo.StageAllAsync();
            await repo.CommitAsync("Commit 1\n\nBody line 1", sig, sig);

            // CopyFileToStreamAsync streams raw binary directly into destination stream
            using (var ms = new MemoryStream())
            {
                var found = await repo.Objects.CopyFileToStreamAsync("HEAD", "blob.bin", ms);
                Assert.True(found);
                Assert.Equal(binaryPayload, ms.ToArray());
            }

            using (var msMissing = new MemoryStream())
            {
                var found = await repo.Objects.CopyFileToStreamAsync("HEAD", "does-not-exist.bin", msMissing);
                Assert.False(found);
                Assert.Equal(0, msMissing.Length);
            }
        }
    }
}
