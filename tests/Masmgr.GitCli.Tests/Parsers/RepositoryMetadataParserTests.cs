using System.IO;
using System.Linq;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;
using static Masmgr.GitCli.Tests.Parsers.ParserTestIds;

namespace Masmgr.GitCli.Tests.Parsers
{
    public class RepositoryMetadataParserTests
    {
        [Theory]
        [InlineData(Sha1A, Sha1A)]
        [InlineData(Sha1A + "\n", Sha1A)]
        [InlineData(Sha1A + "\r\n" + Sha1B + " HEAD^{}\r\n", Sha1B)]
        public void DereferencedHead_ReturnsThePeeledIdWhenPresent(string output, string expected) =>
            Assert.Equal(expected, RepositoryInfoParser.ParseDereferencedHead(output).Sha);

        [Theory]
        [InlineData("")]
        [InlineData("bad\n" + Sha1B + " HEAD^{}\n")]
        [InlineData(Sha1A + "\ninvalid HEAD^{}\n")]
        [InlineData(Sha1A + "\n" + Sha1B + " other^{}\n")]
        [InlineData(Sha1A + "\n" + Sha1B + " HEAD^{}\nextra\n")]
        [InlineData(Sha1A + "\n" + Sha1B + "0123456789abcdef01234567 HEAD^{}\n")]
        public void DereferencedHead_RejectsMalformedOutput(string output) =>
            Assert.Throws<InvalidDataException>(() => RepositoryInfoParser.ParseDereferencedHead(output));

        [Theory]
        [InlineData(".git\nfalse\n\n", ".git", false, "")]
        [InlineData("/repo/.git\r\nfalse\r\n../../\r\n", "/repo/.git", false, "../../")]
        [InlineData(".git\nfalse\n/path with spaces\u3000\n", ".git", false, "/path with spaces\u3000")]
        [InlineData(".\nfalse\n", ".", false, null)]
        [InlineData(".\ntrue\n", ".", true, null)]
        public void RepositoryLocation_PreservesWorktreePathAndAbsentLine(
            string output, string directory, bool bare, string? workTree)
        {
            var parsed = RepositoryLocationParser.Parse(output);
            Assert.True(parsed.HasValue);
            Assert.Equal(directory, parsed.Value.GitDirectory);
            Assert.Equal(bare, parsed.Value.IsBare);
            Assert.Equal(workTree, parsed.Value.WorkTreePath);
        }

        [Theory]
        [InlineData("")]
        [InlineData(".git\n")]
        [InlineData(".git\nunknown\n")]
        [InlineData(".git\nfalse\n../\nextra\n")]
        [InlineData(".git\nfalse\n \n")]
        [InlineData(".git\nfalse\n../\0\n")]
        [InlineData(".git\0\nfalse\n\n")]
        public void RepositoryLocation_RejectsMalformedOutput(string output)
        {
            Assert.Null(RepositoryLocationParser.Parse(output));
        }

        [Theory]
        [InlineData(".git\nfalse\n/root\nrefs/heads/main\n", false, "refs/heads/main")]
        [InlineData(".git\r\nfalse\r\n/root\r\nHEAD\r\n", false, "HEAD")]
        [InlineData(".git\ntrue\nrefs/heads/main", true, "refs/heads/main")]
        [InlineData(".git\ntrue\nrefs/tags/HEAD", true, "refs/tags/HEAD")]
        [InlineData(".git\ntrue\n", true, null)]
        [InlineData(".git\nfalse\n/root\n", false, null)]
        public void RepositoryInfo_PreservesHeadReference(string output, bool bare, string? expectedReference)
        {
            var info = RepositoryInfoParser.Parse(output, headOmitted: expectedReference == null);
            Assert.True(info.HasValue);
            Assert.Equal(".git", info.Value.GitDirectory);
            Assert.Equal(bare, info.Value.IsBare);
            Assert.Equal(bare ? null : "/root", info.Value.WorkTree);
            Assert.Equal(expectedReference, info.Value.HeadReference);
        }

        [Theory]
        [InlineData("", true)]
        [InlineData(".git\nfalse\n", true)]
        [InlineData(".git\nfalse\n\nHEAD\n", false)]
        [InlineData(".git\nfalse\n/path\0\nHEAD\n", false)]
        [InlineData(".git\nfalse\n/root\n", false)]
        [InlineData("\nfalse\n/root\nHEAD\n", false)]
        [InlineData(".git\nunknown\nHEAD\n", false)]
        [InlineData(".git\nfalse\n/root\n\n", false)]
        [InlineData(".git\nfalse\n/root\nnot-a-ref\n", false)]
        [InlineData(".git\nfalse\n/root\nHEAD\n", true)]
        [InlineData(".git\nfalse\n/root\nHEAD\nextra\n", false)]
        public void RepositoryInfo_RejectsInvalidOrUnexpectedFields(string output, bool headOmitted)
        {
            Assert.Null(RepositoryInfoParser.Parse(output, headOmitted));
        }

        [Theory]
        [InlineData("refs/heads/main\u3000\r\n", "refs/heads/main\u3000")]
        [InlineData("refs/heads/topic", "refs/heads/topic")]
        [InlineData("refs/heads/\n", null)]
        [InlineData("HEAD\n", null)]
        [InlineData("refs/heads/main\0\n", null)]
        [InlineData("refs/heads/main\nextra\n", null)]
        [InlineData("", null)]
        public void SymbolicHead_RequiresOneFullReference(string output, string? expected)
        {
            Assert.Equal(expected, RepositoryInfoParser.ParseSymbolicHead(output));
        }

        [Theory]
        [InlineData(".git", ".git")]
        [InlineData("  .git \n", "  .git ")]
        [InlineData("/root\u3000\r\n", "/root\u3000")]
        [InlineData("", null)]
        [InlineData("\n", null)]
        [InlineData(" \n", null)]
        [InlineData("dir\0other", null)]
        [InlineData("/root\nextra\n", null)]
        [InlineData("/root\n\n", null)]
        public void RepositoryPath_RequiresOneNonblankLineAndPreservesWhitespace(string output, string? expected)
        {
            Assert.Equal(expected, RepositoryLocationParser.ParsePath(output));
        }

        [Fact]
        public void Clean_OnlyRemovesTheActionPrefixAndLineEnding()
        {
            const string output = "Would remove foo\r\nRemoving  foo \nSkipping repository nested\nWould remove \u3000foo\u3000\r\n";
            Assert.Equal(new[] { "foo", " foo ", "\u3000foo\u3000" }, CleanParser.Parse(output));
        }

        [Fact]
        public void Submodules_KeepWhitespaceAroundPathsWithAndWithoutDescriptions()
        {
            var modules = SubmoduleParser.Parse($" {Sha1A} \u3000lib\u3000 (v1)\r\n-{Sha1B}  lib \n");
            Assert.Equal("\u3000lib\u3000", modules[0].Path);
            Assert.Equal("v1", modules[0].Describe);
            Assert.Equal(" lib ", modules[1].Path);
            Assert.Null(modules[1].Describe);
        }

        [Theory]
        [InlineData("\n", 40)]
        [InlineData("\r\n", 64)]
        [InlineData("\r", 40)]
        public void WorktreeRecords_KeepFieldsTogetherAndTreatZeroHeadAsUnborn(string newline, int width)
        {
            var id = new string('a', width);
            var input = string.Join(newline, new[]
            {
                "worktree /src/main", "HEAD " + id, "branch refs/heads/main", "locked reason", "",
                "worktree /src/new", "HEAD " + new string('0', width), "branch refs/heads/new", "",
                "worktree /src/other", "HEAD " + id, "detached", "prunable reason"
            });

            var trees = WorktreeParser.Parse(input);
            Assert.Equal(3, trees.Count);
            Assert.Equal(id, trees[0].HeadId?.Sha);
            Assert.Equal("main", trees[0].BranchName);
            Assert.True(trees[0].IsLocked);
            Assert.Null(trees[1].HeadId);
            Assert.Equal("new", trees[1].BranchName);
            Assert.True(trees[2].IsDetached);
            Assert.True(trees[2].IsPrunable);
            Assert.Null(trees[2].BranchName);
        }

        [Fact]
        public void WorktreeParser_ReportsLockedAndPrunableWorktrees()
        {
            var wtOut =
                "worktree C:/repo\n" +
                $"HEAD {Sha1A}\n" +
                "branch refs/heads/main\n\n" +
                "worktree C:/repo-wt\n" +
                $"HEAD {Sha1B}\n" +
                "detached\n" +
                "locked\n" +
                "prunable gitdir file points to non-existent location\n\n";
            var wts = WorktreeParser.Parse(wtOut);
            Assert.Equal(2, wts.Count);
            Assert.Equal("main", wts[0].BranchName);
            Assert.True(wts[1].IsDetached);
            Assert.True(wts[1].IsLocked);
            Assert.True(wts[1].IsPrunable);
        }

        [Fact]
        public void Submodules_OnlyCheckedOutModulesHaveDescriptions()
        {
            var modules = SubmoduleParser.Parse(
                $"-{Sha1A} lib (copy)\nU{Sha1B} lib (old)\n {Sha1A} lib (copy) (v1)\n+{Sha1C} lib (new) (heads/main)\n");
            Assert.Equal("lib (copy)", modules[0].Path);
            Assert.Null(modules[0].Describe);
            Assert.Equal("lib (old)", modules[1].Path);
            Assert.Null(modules[1].Describe);
            Assert.Equal("lib (copy)", modules[2].Path);
            Assert.Equal("v1", modules[2].Describe);
            Assert.Equal("lib (new)", modules[3].Path);
            Assert.Equal("heads/main", modules[3].Describe);
        }

        [Fact]
        public void SubmoduleParser_MapsAllStatusPrefixes()
        {
            var subOut =
                $" {Sha1A} libs/core (v1.0.0)\n" +
                $"-{Sha1B} libs/uninit\n" +
                $"+{Sha1C} libs/dirty (heads/main)\n" +
                $"U{Sha1A} libs/conflict\n";
            var subs = SubmoduleParser.Parse(subOut);
            Assert.Equal(4, subs.Count);
            Assert.Equal(SubmoduleStatus.Initialized, subs[0].Status);
            Assert.Equal("v1.0.0", subs[0].Describe);
            Assert.Equal(SubmoduleStatus.Uninitialized, subs[1].Status);
            Assert.Equal(SubmoduleStatus.Modified, subs[2].Status);
            Assert.Equal(SubmoduleStatus.MergeConflict, subs[3].Status);
        }

        [Fact]
        public void ConfigParser_ReadsNullDelimitedEntries()
        {
            var configOut = "user.name\nTaro\0core.autocrlf\ntrue\0";
            var configs = ConfigParser.ParseNullDelimited(configOut, ConfigurationLevel.Local);
            Assert.Equal(2, configs.Count);
            Assert.Equal("Taro", configs.Single(c => c.Key == "user.name").Value);
        }

        [Fact]
        public void GitProgressParser_ReadsPercentageAndCounts()
        {
            Assert.True(GitProgressParser.TryParse("Receiving objects:  42% (42/100)", out var prog));
            Assert.Equal("Receiving objects", prog!.Phase);
            Assert.Equal(42, prog.Percentage);
            Assert.Equal(42, prog.Current);
            Assert.Equal(100, prog.Total);
            Assert.False(GitProgressParser.TryParse("not a progress line", out _));
        }
    }
}
