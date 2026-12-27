using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class BlameIntegrationTests
    {
        [Fact]
        public async Task BlameContent_PreservesEmbeddedCarriageReturn()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, "lines.txt"), "first\rsecond\nlast\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("embedded CR");

            var lines = await repo.BlameAsync("lines.txt");
            Assert.Equal(2, lines.Count);
            Assert.Equal("first\rsecond", lines[0].LineContent);
            Assert.Equal("last", lines[1].LineContent);
        }

        [Fact]
        public async Task Blame_MapsAuthorsAcrossTheFullFileAndSelectedRange()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

            var alice = new Signature("Alice", "alice@example.com", new DateTimeOffset(2026, 2, 1, 10, 0, 0, TimeSpan.Zero));
            var bob = new Signature("Bob", "bob@example.com", new DateTimeOffset(2026, 2, 2, 10, 0, 0, TimeSpan.Zero));

            var file = Path.Combine(temp.Path, "notes.txt");
            File.WriteAllText(file, "line1\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Alice adds line1", alice, alice);

            File.WriteAllText(file, "line1\nline2\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Bob adds line2", bob, bob);

            // Blame full and line-range
            var blameAll = await repo.BlameAsync("notes.txt");
            Assert.Equal(2, blameAll.Count);
            Assert.Equal("Alice", blameAll[0].Author.Name);
            Assert.Equal("line1", blameAll[0].LineContent);
            Assert.Equal("Bob", blameAll[1].Author.Name);
            Assert.Equal("line2", blameAll[1].LineContent);

            var blameRange = await repo.BlameAsync("notes.txt", new BlameOptions { StartLine = 2, EndLine = 2 });
            Assert.Single(blameRange);
            Assert.Equal("Bob", blameRange[0].Author.Name);
        }
    }
}
