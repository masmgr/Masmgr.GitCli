using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Masmgr.GitCli.Tests.Integration
{
    internal static class TaggedHistoryFixture
    {
        internal const string JapaneseText = "タグ間の日本語コンテンツ\n2行目";
        internal static byte[] FirstImage => new byte[] { 0x00, 0x01, 0x0A, 0x0D, 0xFF, 0x00, 0x42 };
        internal static byte[] SecondImage => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 };

        internal static async Task<GitRepository> CreateAsync(string path)
        {
            var repo = await TempDirectory.CreateInitializedRepoAsync(path);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(path, "keep.txt"), "unchanged\n");
            File.WriteAllText(Path.Combine(path, "original.txt"), "line1\nline2\nline3\nline4\nline5\n");
            File.WriteAllBytes(Path.Combine(path, "image.bin"), FirstImage);
            await repo.StageAllAsync();
            await repo.CommitAsync("v1 commit", sig, sig);
            await repo.Tags.AddAsync("v1.0");

            await repo.Index.MoveAsync("original.txt", "renamed.txt");
            File.WriteAllBytes(Path.Combine(path, "image.bin"), SecondImage);
            File.WriteAllText(Path.Combine(path, "日本語.txt"), JapaneseText, new UTF8Encoding(false));
            await repo.StageAllAsync();
            await repo.CommitAsync("v2 commit", sig, sig);
            await repo.Tags.AddAnnotatedAsync("v2.0", "Release 2.0", sig);
            return repo;
        }
    }
}
