using System;
using System.IO;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Operations;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class FileStatusQueryTests
    {
        [Theory]
        [InlineData(FileStatus.NewInWorkdir)]
        [InlineData(FileStatus.Ignored)]
        public void Alias_SkipsOnlyWorktreeEntries(FileStatus worktreeState)
        {
            var worktree = new StatusEntry("file", worktreeState);
            var deletion = new StatusEntry("file", FileStatus.DeletedFromIndex);

            Assert.Null(FileStatusQuery.MatchEntries("file", new[] { worktree }, worktreeAlias: true));
            Assert.Equal(FileStatus.DeletedFromIndex,
                FileStatusQuery.MatchEntries("file", new[] { worktree, deletion }, worktreeAlias: true));
            Assert.Equal(worktreeState | FileStatus.DeletedFromIndex,
                FileStatusQuery.MatchEntries("file", new[] { worktree, deletion }));
        }

        [Fact]
        public void CleanFile_HasAnExactMatchEvenWhenItsFlagsAreZero()
        {
            var clean = new StatusEntry("file", FileStatus.Unaltered);
            var child = new StatusEntry("file/child", FileStatus.DeletedFromIndex);

            Assert.Null(FileStatusQuery.MatchEntries("file", Array.Empty<StatusEntry>()));
            Assert.Equal(FileStatus.Unaltered, FileStatusQuery.MatchEntries("file", new[] { child, clean }));
            Assert.Throws<ArgumentException>("path", () => FileStatusQuery.MatchEntries("file", new[] { child }));
        }

        [Theory]
        [InlineData("File")]
        [InlineData("FILE/child")]
        [InlineData("file2")]
        public void Alias_StillRejectsUnrelatedUntrackedPaths(string path)
        {
            var unrelated = new StatusEntry(path, FileStatus.NewInWorkdir);
            Assert.Throws<InvalidDataException>(() =>
                FileStatusQuery.MatchEntries("file", new[] { unrelated }, worktreeAlias: true));
        }
    }
}
