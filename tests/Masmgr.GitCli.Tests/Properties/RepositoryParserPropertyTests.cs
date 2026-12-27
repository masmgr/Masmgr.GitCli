using System.Linq;
using FsCheck;
using FsCheck.Xunit;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;

namespace Masmgr.GitCli.Tests.Properties
{
    public class RepositoryParserPropertyTests
    {
        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void StatusPorcelainV2Parser_RoundTripsPathsAndHeaders(
            ValidSha1 headSha,
            NullDelimitedPath modifiedPath,
            NullDelimitedPath renamedNewPath,
            NullDelimitedPath renamedOldPath,
            NullDelimitedPath untrackedPath,
            NonNegativeInt ahead,
            NonNegativeInt behind)
        {
            var shaLower = headSha.Value.ToLowerInvariant();
            var output = string.Join("\0", new[]
            {
                $"# branch.oid {shaLower}",
                "# branch.head main",
                "# branch.upstream origin/main",
                $"# branch.ab +{ahead.Get} -{behind.Get}",
                $"1 M. N... 100644 100644 100644 {shaLower} {shaLower} {modifiedPath.Value}",
                $"2 R. N... 100644 100644 100644 {shaLower} {shaLower} R100 {renamedNewPath.Value}",
                renamedOldPath.Value,
                $"? {untrackedPath.Value}",
                ""
            });

            var status = StatusPorcelainV2Parser.Parse(output);

            Assert.Equal("main", status.BranchName);
            Assert.Equal(new ObjectId(shaLower), status.HeadCommitId);
            Assert.Equal(ahead.Get, status.AheadBy);
            Assert.Equal(behind.Get, status.BehindBy);
            Assert.Equal(3, status.Entries.Count);
            Assert.True(status.IsDirty);

            Assert.Equal(modifiedPath.Value, status.Entries[0].FilePath);
            Assert.Equal(FileStatus.ModifiedInIndex, status.Entries[0].State);

            Assert.Equal(renamedNewPath.Value, status.Entries[1].FilePath);
            Assert.Equal(renamedOldPath.Value, status.Entries[1].OldFilePath);
            Assert.Equal(FileStatus.RenamedInIndex, status.Entries[1].State);

            Assert.Equal(untrackedPath.Value, status.Entries[2].FilePath);
            Assert.Equal(FileStatus.NewInWorkdir, status.Entries[2].State);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void Worktrees_KeepTheSameRecordsAcrossLineEndings(ValidSha1 head, GitRelativePath path)
        {
            var lf = $"worktree {path.Value}\nHEAD {head.Value}\nbranch refs/heads/main\nlocked\n\n" +
                     $"worktree other\nHEAD {head.Value}\ndetached\nprunable\n";
            var expected = WorktreeParser.Parse(lf);
            Assert.Equal(2, expected.Count);
            Assert.Equal(path.Value, expected[0].Path);
            Assert.Equal(new ObjectId(head.Value), expected[0].HeadId);
            Assert.Equivalent(expected, WorktreeParser.Parse(lf.Replace("\n", "\r\n")), strict: true);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void ConfigParser_RoundTripsKeysAndMultilineValues(
            SingleLineText keySuffix,
            MultilineMessage value)
        {
            var key = "custom." + keySuffix.Value.Replace(" ", "-");
            var output = $"{key}\n{value.FullMessage}\0";

            var entries = ConfigParser.ParseNullDelimited(output, ConfigurationLevel.Local);

            Assert.Single(entries);
            Assert.Equal(key, entries[0].Key);
            Assert.Equal(value.FullMessage, entries[0].Value);
            Assert.Equal(ConfigurationLevel.Local, entries[0].Level);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void RefParser_Branches_RoundTripsAheadBehindAndSkipsRemoteHead(
            ValidSha1 tipSha,
            NonNegativeInt ahead,
            NonNegativeInt behind)
        {
            var lines = new[]
            {
                $"refs/heads/main\tmain\t{tipSha.Value}\t*\torigin/main\tahead {ahead.Get}, behind {behind.Get}",
                $"refs/remotes/origin/HEAD\torigin/HEAD\t{tipSha.Value}\t \t\t",
                $"refs/remotes/origin/main\torigin/main\t{tipSha.Value}\t \t\t"
            };

            var branches = RefParser.ParseBranches(string.Join("\n", lines));

            Assert.Equal(2, branches.Count);
            var main = branches.Single(b => !b.IsRemote);
            Assert.True(main.IsCurrentRepositoryHead);
            Assert.Equal(new ObjectId(tipSha.Value), main.TipId);
            Assert.Equal(ahead.Get, main.AheadBy);
            Assert.Equal(behind.Get, main.BehindBy);
        }
    }
}
