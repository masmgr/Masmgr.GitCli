using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;
using static Masmgr.GitCli.Tests.Parsers.ParserTestIds;

namespace Masmgr.GitCli.Tests.Parsers
{
    public class StatusParserTests
    {
        [Fact]
        public void Status_DetachedHeadKeepsCommitIdWithoutBranchName()
        {
            var status = StatusPorcelainV2Parser.Parse($"# branch.oid {Sha1A}\0# branch.head (detached)\0");
            Assert.Null(status.BranchName);
            Assert.Equal(new ObjectId(Sha1A), status.HeadCommitId);
        }

        [Fact]
        public void Status_IgnoresUnsignedAndMalformedTrackingCounts()
        {
            var status = StatusPorcelainV2Parser.Parse("# branch.ab +12 -3 x7 +? -?\0");
            Assert.Equal(12, status.AheadBy);
            Assert.Equal(3, status.BehindBy);
        }

        [Theory]
        [InlineData("? ")]
        [InlineData("! ")]
        [InlineData("1 M")]
        [InlineData("1 M. N...")]
        [InlineData("2 R. N...")]
        [InlineData("u UU N...")]
        [InlineData("1XM. N... 100644 100644 100644 " + Sha1A + " " + Sha1B + " bad path")]
        public void Status_SkipsMalformedEntriesWithoutConsumingNextRecord(string malformed)
        {
            var status = StatusPorcelainV2Parser.Parse($"{malformed}\0? kept.txt\0");
            var entry = Assert.Single(status);
            Assert.Equal("kept.txt", entry.FilePath);
            Assert.Equal(FileStatus.NewInWorkdir, entry.State);
        }

        [Fact]
        public void Status_RenameWithoutOriginalPathKeepsDestination()
        {
            var output = $"2 R. N... 100644 100644 100644 {Sha1A} {Sha1B} R100 new name.txt";
            var entry = Assert.Single(StatusPorcelainV2Parser.Parse(output));
            Assert.Equal("new name.txt", entry.FilePath);
            Assert.Equal(FileStatus.RenamedInIndex, entry.State);
            Assert.Null(entry.OldFilePath);
        }

        [Theory]
        [InlineData("(NULL)")]
        [InlineData("(null)")]
        [InlineData("(detached)")]
        public void Status_MarkersRequireHeadResolution(string marker)
        {
            var status = StatusPorcelainV2Parser.ParseRecords($"# branch.head {marker}\0", true);
            Assert.True(status.HasAmbiguousBranchName);
        }

        [Fact]
        public void Status_OnlyRemovesTheHeaderAndRecordDelimiters()
        {
            var status = StatusPorcelainV2Parser.Parse("# branch.head \u3000topic\u3000\0# branch.upstream origin/topic\u3000\0");
            Assert.Equal("\u3000topic\u3000", status.BranchName);
            Assert.Equal("origin/topic\u3000", status.UpstreamBranchName);
        }

        [Theory]
        [InlineData(40)]
        [InlineData(64)]
        public void Status_ReportsZeroHeadAsUnborn(int width)
        {
            var status = StatusPorcelainV2Parser.Parse("# branch.oid " + new string('0', width) + "\0# branch.head main\0");
            Assert.Null(status.HeadCommitId);
            Assert.Equal("main", status.BranchName);
        }

        [Fact]
        public void StatusPorcelainV2Parser_ParsesHeadersAndAllEntryTypes()
        {
            var output = string.Join("\0", new[]
            {
                $"# branch.oid {Sha1A}",
                "# branch.head main",
                "# branch.upstream origin/main",
                "# branch.ab +2 -1",
                $"1 M. N... 100644 100644 100644 {Sha1A} {Sha1B} src/Program.cs",
                $"1 .M N... 100644 100644 100644 {Sha1A} {Sha1B} docs/日本語 ファイル.txt",
                $"2 R. N... 100644 100644 100644 {Sha1A} {Sha1B} R100 new name.txt",
                "old name.txt",
                $"u UU N... 100644 100644 100644 100644 {Sha1A} {Sha1B} {Sha1C} conflict.txt",
                "? untracked/new file.cs",
                "! bin/debug.dll",
                ""
            });

            var status = StatusPorcelainV2Parser.Parse(output);

            Assert.Equal("main", status.BranchName);
            Assert.Equal(new ObjectId(Sha1A), status.HeadCommitId);
            Assert.Equal("origin/main", status.UpstreamBranchName);
            Assert.Equal(2, status.AheadBy);
            Assert.Equal(1, status.BehindBy);
            Assert.True(status.IsDirty);

            Assert.Contains(status.Staged, e => e.FilePath == "src/Program.cs" && e.State == FileStatus.ModifiedInIndex);
            Assert.Contains(status.Modified, e => e.FilePath == "docs/日本語 ファイル.txt" && e.State == FileStatus.ModifiedInWorkdir);
            Assert.Contains(status.RenamedInIndex, e => e.FilePath == "new name.txt" && e.OldFilePath == "old name.txt");
            Assert.Contains(status.Conflicted, e => e.FilePath == "conflict.txt");
            Assert.Contains(status.Untracked, e => e.FilePath == "untracked/new file.cs");
            Assert.Contains(status.Ignored, e => e.FilePath == "bin/debug.dll");
        }

        [Theory]
        [InlineData("D.", FileStatus.DeletedFromIndex)]
        [InlineData("A.", FileStatus.NewInIndex)]
        [InlineData("C.", FileStatus.NewInIndex)]
        [InlineData("T.", FileStatus.TypeChangeInIndex)]
        [InlineData(".D", FileStatus.DeletedFromWorkdir)]
        [InlineData(".A", FileStatus.NewInWorkdir)]
        [InlineData(".R", FileStatus.RenamedInWorkdir)]
        [InlineData(".T", FileStatus.TypeChangeInWorkdir)]
        [InlineData("MD", FileStatus.ModifiedInIndex | FileStatus.DeletedFromWorkdir)]
        public void StatusPorcelainV2Parser_MapsAllIndexAndWorkdirCodes(string xy, FileStatus expected)
        {
            var output = $"1 {xy} N... 100644 100644 100644 {Sha1A} {Sha1B} target.txt\0";
            var status = StatusPorcelainV2Parser.Parse(output);

            var entry = Assert.Single(status);
            Assert.Equal(expected, entry.State);

            if ((expected & FileStatus.DeletedFromIndex) != 0)
            {
                Assert.Single(status.Removed);
            }

            if ((expected & FileStatus.DeletedFromWorkdir) != 0)
            {
                Assert.Single(status.Missing);
            }

            if ((expected & FileStatus.RenamedInWorkdir) != 0)
            {
                Assert.Single(status.RenamedInWorkDir);
            }
        }
    }
}
