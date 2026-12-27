using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class FileContentTests
    {
        [Fact]
        public async Task ListTree_TreatsPathspecMagicAsPartOfTheFileName()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            const string name = ":(literal)README.md";
            // Use Git's tree format so the test also runs on filesystems that reject colons.
            var git = new CliWrapGitCommandExecutor();
            var blob = await git.ExecuteAsync(new GitCommandRequest(new[] { "hash-object", "-w", "--stdin" }, temp.Path, "data"));
            var id = blob.StandardOutput.Trim();
            var tree = await git.ExecuteAsync(new GitCommandRequest(new[] { "mktree" }, temp.Path,
                $"100644 blob {id}\t{name}\n100644 blob {id}\tREADME.md\n"));

            Assert.Equal(new[] { name }, await repo.Objects.ListTreeAsync(tree.StandardOutput.Trim(), "/" + name));
        }

        [Fact]
        public async Task ReadFile_UsesTheRequestedTagForBinaryAndTextContent()
        {
            using var temp = new TempDirectory();
            var repo = await TaggedHistoryFixture.CreateAsync(temp.Path);

            var jpText = await repo.Objects.ReadFileTextAsync("v2.0", "日本語.txt");
            Assert.Equal(TaggedHistoryFixture.JapaneseText, jpText);
            Assert.Equal(TaggedHistoryFixture.FirstImage, await repo.Objects.ReadFileBytesAsync("v1.0", "image.bin"));
            Assert.Equal(TaggedHistoryFixture.SecondImage, await repo.Objects.ReadFileBytesAsync("v2.0", "image.bin"));
            Assert.Null(await repo.Objects.ReadFileBytesAsync("v1.0", "日本語.txt"));
            Assert.Null(await repo.Objects.ReadFileTextAsync("v1.0", "日本語.txt"));
        }

        [Fact]
        public async Task ListTree_ReflectsRenamesAndAdditionsAtTheTag()
        {
            using var temp = new TempDirectory();
            var repo = await TaggedHistoryFixture.CreateAsync(temp.Path);

            var treeFiles = await repo.Objects.ListTreeAsync("v2.0");
            Assert.Contains("keep.txt", treeFiles);
            Assert.Contains("renamed.txt", treeFiles);
            Assert.Contains("日本語.txt", treeFiles);
            Assert.DoesNotContain("original.txt", treeFiles);
        }

        [Fact]
        public async Task ListTree_SubdirectoryPathsCanBeReadWithExplicitEncoding()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            var subDir = Path.Combine(temp.Path, "sub");
            Directory.CreateDirectory(subDir);
            File.WriteAllText(Path.Combine(subDir, "utf16.txt"), "UTF16日本語", Encoding.Unicode);
            await repo.StageAllAsync();
            await repo.CommitAsync("Add utf16 in sub", sig, sig);

            var subTree = await repo.Objects.ListTreeAsync("HEAD", "sub");
            Assert.Equal(new[] { "sub/utf16.txt" }, subTree);
            Assert.Empty(await repo.Objects.ListTreeAsync("HEAD", "no-such-dir"));

            var utf16Text = await repo.Objects.ReadFileTextAsync("HEAD", subTree[0], Encoding.Unicode);
            Assert.Equal("UTF16日本語", utf16Text);
        }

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
