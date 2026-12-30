using System.Linq;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;

namespace Masmgr.GitCli.Tests.Parsers
{
    public class DiffParserTests
    {
        [Theory]
        [InlineData("R095\0old")]
        [InlineData("C100")]
        [InlineData("M")]
        public void NameStatus_IgnoresIncompleteTrailingRecord(string tail)
        {
            var entry = Assert.Single(DiffParser.ParseNameStatusZ("A\0kept\0" + tail));
            Assert.Equal("kept", entry.Path);
            Assert.Equal(ChangeKind.Added, entry.Status);
        }

        [Theory]
        [InlineData("from-name", "from-stat", "from-name")]
        [InlineData(null, "from-stat", "from-stat")]
        public void Merge_PrefersNameStatusOldPathWithStatisticsFallback(string? name, string stat, string expected)
        {
            var names = new[] { new DiffEntry("new", ChangeKind.Renamed, name) };
            var stats = new[] { new DiffEntry("new", ChangeKind.Modified, stat) };
            Assert.Equal(expected, Assert.Single(DiffParser.Merge(names, stats)).OldPath);
        }

        [Theory]
        [InlineData(40)]
        [InlineData(64)]
        public void RawDiff_RejectsMalformedHeadersAndIncompleteCopies(int width)
        {
            var id = new string('a', width);
            var header = $":100644 100644 {id} {id} ";
            Assert.Empty(DiffParser.ParseRawZ(header + "\0file\0"));
            Assert.Empty(DiffParser.ParseRawZ(header + "C100\0old\0"));
            Assert.Empty(DiffParser.ParseRawZ($":100644 100644 {id} short M\0file\0"));
            Assert.Empty(DiffParser.ParseRawZ($":100644 100644 {id.Substring(1)} {id.Substring(1)} M\0file\0"));
            foreach (var index in new[] { 0, 7, 14, header.Length - 1 })
            {
                var malformed = header.Remove(index, 1).Insert(index, "!");
                Assert.Empty(DiffParser.ParseRawZ(malformed + "M\0file\0"));
            }
            var copy = Assert.Single(DiffParser.ParseRawZ(header + "C100\0old\0new\0"));
            Assert.Equal(ChangeKind.Copied, copy.Status);
            Assert.Equal("old", copy.OldPath);
            Assert.Equal("new", copy.Path);
            Assert.Equal(100, copy.SimilarityPercentage);
        }

        [Fact]
        public void Merge_ConsumesEachStatisticOnceWhenPathsRepeatOrArriveOutOfOrder()
        {
            var names = DiffParser.ParseNameStatusZ("U\0shared\0A\0other\0M\0shared\0M\0shared\0");
            var stats = DiffParser.ParseNumStatZ("0\t0\tshared\0" + "4\t1\tshared\0" + "2\t0\tother\0");
            var merged = DiffParser.Merge(names, stats);

            Assert.Equal(new[] { 0, 2, 4, 0 }, merged.Select(entry => entry.LinesAdded));
            Assert.Equal(1, merged[2].LinesDeleted);
            Assert.Same(names[3], merged[3]);
        }

        [Fact]
        public void DiffParser_ParsesAndMergesNameStatusAndNumStatIncludingRenamesAndBinary()
        {
            var nameStatus = string.Join("\0", new[]
            {
                "M", "src/App.cs",
                "R095", "old/file.txt", "new/file.txt",
                "A", "assets/logo.png",
                ""
            });

            var numStat = string.Join("\0", new[]
            {
                "12\t3\tsrc/App.cs",
                "2\t1\t", "old/file.txt", "new/file.txt",
                "-\t-\tassets/logo.png",
                ""
            });

            var ns = DiffParser.ParseNameStatusZ(nameStatus);
            var stats = DiffParser.ParseNumStatZ(numStat);
            var merged = DiffParser.Merge(ns, stats);

            Assert.Equal(3, merged.Count);

            var app = merged.Single(e => e.Path == "src/App.cs");
            Assert.Equal(ChangeKind.Modified, app.Status);
            Assert.Equal(12, app.LinesAdded);
            Assert.Equal(3, app.LinesDeleted);

            var renamed = merged.Single(e => e.Path == "new/file.txt");
            Assert.Equal(ChangeKind.Renamed, renamed.Status);
            Assert.Equal("old/file.txt", renamed.OldPath);
            Assert.Equal(95, renamed.SimilarityPercentage);
            Assert.Equal(2, renamed.LinesAdded);
            Assert.Equal(1, renamed.LinesDeleted);

            var bin = merged.Single(e => e.Path == "assets/logo.png");
            Assert.Equal(ChangeKind.Added, bin.Status);
            Assert.True(bin.IsBinary);
        }
    }
}
