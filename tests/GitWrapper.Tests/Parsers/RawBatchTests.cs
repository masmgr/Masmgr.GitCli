using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Parsers;
using Xunit;

namespace GitWrapper.Tests.Parsers
{
    public class RawBatchTests
    {
        [Fact]
        public void PathBatch_RejectsUnrelatedMissingResponse()
        {
            Assert.Throws<InvalidDataException>(() => CatFileBatchParser.ParseInto(
                Encoding.ASCII.GetBytes("HEAD:b missing\n"), new[] { "a" },
                new Dictionary<string, byte[]?>(), new[] { "HEAD:a" }));
        }

        [Theory]
        [InlineData(40)]
        [InlineData(64)]
        public void RawDiffAndSummary_PreserveFields(int width)
        {
            var sha = new string('a', width);
            var zero = new string('0', width);
            var changes = DiffParser.ParseRawZ($":100644 100644 {sha} {sha} R095\0a\nb\0c\td\0:100644 000000 {sha} {zero} D\0gone\0");
            Assert.Equal("a\nb", changes[0].OldPath);
            Assert.Equal("c\td", changes[0].Path);
            Assert.Equal(95, changes[0].SimilarityPercentage);
            Assert.Equal(sha, changes[0].NewObjectId!.Sha);
            Assert.Null(changes[1].NewObjectId);
            Assert.Equal(sha, changes[1].OldObjectId!.Sha);
            var summary = Assert.Single(LogParser.ParseSummaries($"{sha}\0\0Author\02024-01-01T12:00:00+09:00\0"));
            Assert.Empty(summary.Subject);
            Assert.Equal(TimeSpan.FromHours(9), summary.AuthorDate.Offset);
        }

        [Theory]
        [InlineData(" blob 3\nab")]
        [InlineData(" blob 1\naX")]
        [InlineData(" blob 1\na\nextra")]
        [InlineData(" tree 0\n\n")]
        [InlineData("0 missing\n")]
        public async Task InvalidBatch_Throws(string suffix)
        {
            var id = new ObjectId(new string('b', 40));
            using var bytes = new MemoryStream(Encoding.ASCII.GetBytes(id.Sha + suffix));
            await Assert.ThrowsAsync<InvalidDataException>(() => BlobBatchReader.ReadAsync(bytes,
                new List<ObjectId> { id }, (_, _, _) => Task.CompletedTask, default));
        }
    }
}
