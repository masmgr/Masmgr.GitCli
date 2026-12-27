using System;
using System.IO;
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
            Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle(wire, new ObjectId(Sha1B)));
            Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle(" " + wire, expected));
            Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle(wire.TrimEnd('\0'), expected));
            Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle(wire + "\0", expected));
            Assert.Throws<InvalidDataException>(() => LogParser.ParseSingle("", expected));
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
                $"{Sha1A} 1 1 1\n" +
                "author Alice\n" +
                "author-mail <alice@example.com>\n" +
                "author-time 1700000000\n" +
                "author-tz +0900\n" +
                "committer Bob\n" +
                "committer-mail <bob@example.com>\n" +
                "committer-time 1700000000\n" +
                "committer-tz +0900\n" +
                "summary Initial commit\n" +
                "filename src/app.cs\n" +
                "\tConsole.WriteLine(\"Hi\");\n";
            var blameLines = BlameParser.Parse(blameOut);
            var bl = Assert.Single(blameLines);
            Assert.Equal(new ObjectId(Sha1A), bl.CommitId);
            Assert.Equal("Alice", bl.Author.Name);
            Assert.Equal("Console.WriteLine(\"Hi\");", bl.LineContent);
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
