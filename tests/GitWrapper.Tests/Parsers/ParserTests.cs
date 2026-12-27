using System;
using System.Linq;
using GitWrapper.Models;
using GitWrapper.Parsers;
using Xunit;

namespace GitWrapper.Tests.Parsers
{
    public class ParserTests
    {
        private const string Sha1A = "0123456789abcdef0123456789abcdef01234567";
        private const string Sha1B = "fedcba9876543210fedcba9876543210fedcba98";
        private const string Sha1C = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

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
        public void TagWire_PreservesMessageAndIgnoresIncompleteRecord()
        {
            const string message = "before\u001fmiddle\u001eafter";
            var record = $"refs/tags/v1\0v1\0tag\0{Sha1A}\0{Sha1B}\0\0\0\0{message}\n\0";
            var tag = Assert.Single(RefParser.ParseTagWire(record + "\r\nrefs/tags/partial\0"));
            Assert.Equal(message, tag.AnnotationMessage);
            Assert.Equal(Sha1B, tag.TargetId.Sha);
        }

        [Fact]
        public void StashParser_PreservesFieldSeparatorInMessage()
        {
            var stash = Assert.Single(StashParser.Parse($"stash@{{0}}\u001f{Sha1A}\u001f\u001fa\u001fb\0"));
            Assert.Equal("a\u001fb", stash.Message);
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

        [Fact]
        public void RefParser_ParsesBranchesAndSkipsRemoteHead()
        {
            var output = string.Join("\n", new[]
            {
                $"refs/heads/main\tmain\t{Sha1A}\t*\torigin/main\tahead 3, behind 2",
                $"refs/heads/feature/test\tfeature/test\t{Sha1B}\t \t\t",
                $"refs/remotes/origin/HEAD\torigin/HEAD\t{Sha1A}\t \t\t",
                $"refs/remotes/origin/main\torigin/main\t{Sha1A}\t \t\t"
            });

            var branches = RefParser.ParseBranches(output);

            Assert.Equal(3, branches.Count);
            var main = branches.Single(b => b.FriendlyName == "main");
            Assert.True(main.IsCurrentRepositoryHead);
            Assert.False(main.IsRemote);
            Assert.Equal("origin/main", main.TrackedBranchName);
            Assert.Equal(3, main.AheadBy);
            Assert.Equal(2, main.BehindBy);

            var remoteMain = branches.Single(b => b.FriendlyName == "origin/main");
            Assert.True(remoteMain.IsRemote);
        }

        [Fact]
        public void RefParser_ParsesLightweightAndAnnotatedTags()
        {
            var lightweight = string.Join("\x1f", new[]
            {
                "refs/tags/v1.0.0", "v1.0.0", "commit", Sha1A, "", "", "", "", ""
            });
            var annotated = string.Join("\x1f", new[]
            {
                "refs/tags/v2.0.0", "v2.0.0", "tag", Sha1B, Sha1A,
                "Release Bot", "<bot@example.com>", "2026-05-01T12:00:00+00:00",
                "Release 2.0.0\n\nNotes here\n"
            });

            var tags = RefParser.ParseTags(lightweight + "\x1e\n" + annotated + "\x1e");

            Assert.Equal(2, tags.Count);

            var t1 = tags.Single(t => t.FriendlyName == "v1.0.0");
            Assert.False(t1.IsAnnotated);
            Assert.Equal(new ObjectId(Sha1A), t1.TargetId);

            var t2 = tags.Single(t => t.FriendlyName == "v2.0.0");
            Assert.True(t2.IsAnnotated);
            Assert.Equal(new ObjectId(Sha1A), t2.TargetId);
            Assert.Equal(new ObjectId(Sha1B), t2.TagObjectId);
            Assert.Equal("Release Bot", t2.Tagger?.Name);
            Assert.Equal("bot@example.com", t2.Tagger?.Email);
            Assert.Contains("Release 2.0.0", t2.AnnotationMessage);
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

        [Fact]
        public void RemoteParser_SelectsExactBranchAndPreservesEmptyTrackingFields()
        {
            const string output = "refs/heads/main\torigin\trefs/heads/shared\nrefs/heads/new\t\t\n";
            Assert.Equal(("refs/heads/main", "origin", "refs/heads/shared"), RemoteParser.ParseTrackingTarget(output, null));
            Assert.Equal(("refs/heads/new", "", ""), RemoteParser.ParseTrackingTarget(output, "refs/heads/new"));
            Assert.Null(RemoteParser.ParseTrackingTarget(output, "refs/heads/absent"));

            var refs = RemoteParser.ParseReferences($"invalid\tbad\n{Sha1A}\trefs/heads/main\n");
            var item = Assert.Single(refs);
            Assert.Equal("refs/heads/main", item.Key);
            Assert.Equal(Sha1A, item.Value.Sha);
        }

        [Fact]
        public void StashConfigRemoteParsers_ParseValidOutputs()
        {
            var stashOut = $"stash@{{0}}\u001f{Sha1A}\u001f2026-02-01T09:00:00+09:00\u001fWIP on main: work\0";
            var stashes = StashParser.Parse(stashOut);
            Assert.Single(stashes);
            Assert.Equal(0, stashes[0].Index);
            Assert.Equal("WIP on main: work", stashes[0].Message);

            var configOut = "user.name\nTaro\0core.autocrlf\ntrue\0";
            var configs = ConfigParser.ParseNullDelimited(configOut, ConfigurationLevel.Local);
            Assert.Equal(2, configs.Count);
            Assert.Equal("Taro", configs.Single(c => c.Key == "user.name").Value);

            var remoteOut = "origin\thttps://example.com/repo.git (fetch)\norigin\tgit@example.com:repo.git (push)\n";
            var remotes = RemoteParser.Parse(remoteOut);
            Assert.Single(remotes);
            Assert.Equal("origin", remotes[0].Name);
            Assert.Equal("https://example.com/repo.git", remotes[0].Url);
            Assert.Equal("git@example.com:repo.git", remotes[0].PushUrl);
        }

        [Fact]
        public void ProgressBlameSubmoduleWorktreeParsers_ParseValidOutputs()
        {
            Assert.True(GitProgressParser.TryParse("Receiving objects:  42% (42/100)", out var prog));
            Assert.Equal("Receiving objects", prog!.Phase);
            Assert.Equal(42, prog.Percentage);
            Assert.Equal(42, prog.Current);
            Assert.Equal(100, prog.Total);
            Assert.False(GitProgressParser.TryParse("not a progress line", out _));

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
    }
}
