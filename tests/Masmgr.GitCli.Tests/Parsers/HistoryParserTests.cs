using System;
using System.IO;
using System.Text;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;
using static Masmgr.GitCli.Tests.Parsers.ParserTestIds;

namespace Masmgr.GitCli.Tests.Parsers
{
    public class HistoryParserTests
    {
        [Theory]
        [InlineData("a..b", Sha1A + "\n^" + Sha1B + "\n", true)]
        [InlineData("a..b", Sha1A + "\n" + Sha1B + "\n", false)]
        [InlineData("a..b", Sha1A + "\n^" + Sha1B + "\nextra\n", false)]
        [InlineData("a...b", Sha1A + "\r\n" + Sha1B + "\r\n", true)]
        [InlineData("a...b", Sha1A + "\n" + Sha1B + "\n^" + Sha1C + "\n^" + Sha1A + "\n", true)]
        [InlineData("a...b", Sha1A + "\n^" + Sha1B + "\n", false)]
        [InlineData("a...b", Sha1A + "\n" + Sha1B + "\n^invalid\n", false)]
        [InlineData("a..b", Sha1A + "\n^" + Sha1B + "0123456789abcdef01234567\n", false)]
        [InlineData("main", Sha1A + "\n^" + Sha1B + "\n", false)]
        public void RevisionRange_RequiresTheExpectedIdsAndExclusions(string revision, string output, bool valid) =>
            Assert.Equal(valid, RevisionRangeParser.IsExpansion(revision, output));

        [Fact]
        public void SingleCommit_RequiresOneCompleteRecordWithTheExpectedId()
        {
            var expected = new ObjectId(Sha1A);
            var wire = string.Join("\0", Sha1A, Sha1B, "A", "a@b", "", "C", "c@d", "", "title", "title\r\nbody", "");
            var commit = LogParser.ParseSingle(wire, expected);
            Assert.Equal(expected, commit.Id);
            Assert.Equal(Sha1B, Assert.Single(commit.Parents).Sha);
            Assert.Equal("title\r\nbody", commit.Message);
            var mismatch = Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle(wire, new ObjectId(Sha1B)));
            Assert.Contains("commit ID", mismatch.Message);
            Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle(" " + wire, expected));
            Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle(wire.TrimEnd('\0'), expected));
            var extra = Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle(wire + wire, expected));
            Assert.Contains("exactly one", extra.Message);
            Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle(wire + "\0", expected));
            Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle("", expected));
        }

        [Theory]
        [InlineData("")]
        [InlineData("\r\n")]
        [InlineData("incomplete")]
        public void LogRecord_ReturnsNullForMissingFields(string record)
        {
            Assert.Null(LogParser.ParseRecord(record));
        }

        [Fact]
        public void LogParser_SkipsInvalidRecordsAndPreservesValidParentsInOrder()
        {
            var fields = new[] { "invalid", $"{Sha1B} invalid {Sha1C}", "A", "a@b", "", "C", "c@d", "", "title", "a\u001fb" };
            var invalid = string.Join("\u001f", fields);
            fields[0] = Sha1A;
            var valid = string.Join("\u001f", fields);
            var commit = Assert.Single(LogParser.Parse($"{invalid}\0\r\n{valid}\0"));
            Assert.Equal(new ObjectId(Sha1A), commit.Id);
            Assert.Equal(new[] { new ObjectId(Sha1B), new ObjectId(Sha1C) }, commit.Parents);
            Assert.Equal("a\u001fb", commit.Message);
        }

        [Fact]
        public void LogWire_RejectsInvalidIdsInCompleteRecordsAndSummaries()
        {
            var invalid = string.Join("\0", "bad-id", "", "A", "a@b", "", "C", "c@d", "", "title", "message", "");
            var record = Assert.Throws<InvalidDataException>(() => LogParser.ParseWire(invalid));
            Assert.Contains("Invalid git log record", record.Message);
            var summary = Assert.Throws<InvalidDataException>(() => LogParser.ParseSummaries("bad-id\0title\0A\0\0"));
            Assert.Contains("summary ID", summary.Message);
        }

        [Fact]
        public void LogParser_ParsesMultilineMessagesAndMergeCommits()
        {
            var record1 = string.Join("\x1f", new[]
            {
                Sha1A,
                $"{Sha1B} {Sha1C}",
                "Taro Yamada",
                "taro@example.com",
                "2026-01-15T10:30:00+09:00",
                "Hanako Sato",
                "hanako@example.com",
                "2026-01-15T11:00:00+09:00",
                "Merge feature branch",
                "Merge feature branch\n\n日本語の複数行コミット本文\n2行目\n"
            });

            var output = record1 + "\0";
            var commits = LogParser.Parse(output);

            Assert.Single(commits);
            var commit = commits[0];
            Assert.Equal(new ObjectId(Sha1A), commit.Id);
            Assert.Equal(2, commit.Parents.Count);
            Assert.Equal(new ObjectId(Sha1B), commit.Parents[0]);
            Assert.Equal(new ObjectId(Sha1C), commit.Parents[1]);
            Assert.Equal("Taro Yamada", commit.Author.Name);
            Assert.Equal("taro@example.com", commit.Author.Email);
            Assert.Equal("Hanako Sato", commit.Committer.Name);
            Assert.Equal("Merge feature branch", commit.MessageShort);
            Assert.Contains("日本語の複数行コミット本文", commit.Message);
        }

        [Theory]
        [InlineData("9223372036854775807", "+0000")]
        [InlineData("253402300799", "+1400")]
        [InlineData("-62135596800", "-1400")]
        [InlineData("0", "+9999")]
        [InlineData("0", "+1460")]
        [InlineData("0", "+0060")]
        [InlineData("0", "+1401")]
        [InlineData("0", "x0530")]
        public void BlameParser_HandlesInvalidDatesAndOffsets(string seconds, string offset)
        {
            var line = Assert.Single(BlameParser.Parse(
                $"{Sha1A} 1 1 1\nauthor-time {seconds}\nauthor-tz {offset}\n\ttext\n"));
            Assert.Equal(TimeSpan.Zero, line.Author.When.Offset);
        }

        [Fact]
        public void BlameParser_ReadsAuthorAndSourceLine()
        {
            var blameOut =
                $"{Sha1A} 7 12 1\n" +
                "author Alice\n" +
                "author-mail <alice@example.com>\n" +
                "author-time 1700000000\n" +
                "author-tz +0900\n" +
                "committer Bob\n" +
                "committer-mail <bob@example.com>\n" +
                "committer-time 1700000100\n" +
                "committer-tz -0530\n" +
                "summary Initial commit\n" +
                "filename src/app.cs\n" +
                "\tConsole.WriteLine(\"Hi\");\n";
            var blameLines = BlameParser.Parse(blameOut);
            var bl = Assert.Single(blameLines);
            Assert.Equal(new ObjectId(Sha1A), bl.CommitId);
            Assert.Equal("Alice", bl.Author.Name);
            Assert.Equal(7, bl.OriginalLineNumber);
            Assert.Equal(12, bl.FinalLineNumber);
            Assert.Equal("alice@example.com", bl.Author.Email);
            Assert.Equal(1700000000, bl.Author.When.ToUnixTimeSeconds());
            Assert.Equal(TimeSpan.FromHours(9), bl.Author.When.Offset);
            Assert.Equal("Bob", bl.Committer.Name);
            Assert.Equal("bob@example.com", bl.Committer.Email);
            Assert.Equal(1700000100, bl.Committer.When.ToUnixTimeSeconds());
            Assert.Equal(TimeSpan.FromMinutes(-330), bl.Committer.When.Offset);
            Assert.Equal("Initial commit", bl.Summary);
            Assert.Equal("src/app.cs", bl.FileName);
            Assert.Equal("Console.WriteLine(\"Hi\");", bl.LineContent);
        }

        [Theory]
        [InlineData("+0545", 345)]
        [InlineData("+1400", 840)]
        [InlineData("-1400", -840)]
        public void BlameParser_PreservesValidOffsets(string zone, int minutes)
        {
            var line = Assert.Single(BlameParser.Parse($"{Sha1A} 1 1\nauthor-time 0\nauthor-tz {zone}\n\ttext\n"));
            Assert.Equal(TimeSpan.FromMinutes(minutes), line.Author.When.Offset);
            Assert.Equal(0, line.Author.When.ToUnixTimeSeconds());
        }

        [Fact]
        public void BlameParser_DecodesOnlyContentWithFileEncodingAndResetsMetadata()
        {
            var bytes = Encoding.UTF8.GetBytes($"{Sha1A} 1 1\nauthor René\nboundary\n\t");
            Array.Resize(ref bytes, bytes.Length + 1);
            bytes[bytes.Length - 1] = 0xe9;
            var decoded = BlameParser.Decode(bytes, Encoding.GetEncoding(28591));
            var lines = BlameParser.Parse(decoded + $"\n{Sha1B} 2 2\n\tsecond");
            Assert.Equal(2, lines.Count);
            Assert.Equal("René", lines[0].Author.Name);
            Assert.Equal("é", lines[0].LineContent);
            Assert.Equal(Sha1B, lines[1].CommitId.Sha);
            Assert.Empty(lines[1].Author.Name);
            Assert.Empty(lines[1].Author.Email);
            Assert.Empty(lines[1].Committer.Name);
            Assert.Empty(lines[1].Committer.Email);
            Assert.Empty(lines[1].Summary);
            Assert.Empty(lines[1].FileName);
        }

        [Fact]
        public void BlameContent_PreservesLoneCrAtEndOfUnterminatedLine()
        {
            var line = Assert.Single(BlameParser.Parse(Sha1A + " 1 1 1\n\tcontent\r"));
            Assert.Equal("content\r", line.LineContent);
        }

        [Theory]
        [InlineData("\n")]
        [InlineData("\r\n")]
        public void BlameContent_SplitsOnLfWithoutDroppingEmbeddedCr(string newline)
        {
            var record = Sha1A + " 1 1 1" + newline + "author A" + newline + "\tfirst\rsecond" + newline;
            var line = Assert.Single(BlameParser.Parse(record));
            Assert.Equal("first\rsecond", line.LineContent);
            Assert.Equal("A", line.Author.Name);
        }

        [Fact]
        public void StashParser_PreservesFieldSeparatorInMessage()
        {
            var stash = Assert.Single(StashParser.Parse($"stash@{{0}}\u001f{Sha1A}\u001f\u001fa\u001fb\0"));
            Assert.Equal("a\u001fb", stash.Message);
        }

        [Fact]
        public void StashParser_ReadsIndexAndMessage()
        {
            var stashOut = $"stash@{{0}}\u001f{Sha1A}\u001f2026-02-01T09:00:00+09:00\u001fWIP on main: work\0";
            var stashes = StashParser.Parse(stashOut);
            Assert.Single(stashes);
            Assert.Equal(0, stashes[0].Index);
            Assert.Equal("WIP on main: work", stashes[0].Message);
        }
    }
}
