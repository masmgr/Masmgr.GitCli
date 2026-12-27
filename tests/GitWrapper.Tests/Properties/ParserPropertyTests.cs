using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FsCheck;
using FsCheck.Xunit;
using GitWrapper.Models;
using GitWrapper.Parsers;
using Xunit;

namespace GitWrapper.Tests.Properties
{
    public class ParserPropertyTests
    {
        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void StatusPorcelainV2Parser_RoundTripsPathsAndHeaders(
            ValidSha1 headSha,
            GitRelativePath modifiedPath,
            GitRelativePath renamedNewPath,
            GitRelativePath renamedOldPath,
            GitRelativePath untrackedPath,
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
        public void LogParser_RoundTripsRandomCommits(
            ValidSha1 commitSha,
            ValidSha1 parentSha1,
            ValidSha1 parentSha2,
            SingleLineText authorName,
            MultilineMessage message)
        {
            var record = string.Join("\u001f", new[]
            {
                commitSha.Value,
                $"{parentSha1.Value} {parentSha2.Value}",
                authorName.Value,
                "author@example.com",
                "2026-06-15T10:20:30+09:00",
                authorName.Value,
                "committer@example.com",
                "2026-06-15T10:20:30+09:00",
                message.Subject,
                message.FullMessage + "\n"
            });

            var commits = LogParser.Parse(record + "\0");

            Assert.Single(commits);
            var parsed = commits[0];
            Assert.Equal(new ObjectId(commitSha.Value), parsed.Id);
            Assert.Equal(2, parsed.Parents.Count);
            Assert.Equal(new ObjectId(parentSha1.Value), parsed.Parents[0]);
            Assert.Equal(new ObjectId(parentSha2.Value), parsed.Parents[1]);
            Assert.Equal(authorName.Value, parsed.Author.Name);
            Assert.Equal(message.Subject, parsed.MessageShort);
            Assert.Equal(message.FullMessage + "\n", parsed.Message);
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
        public async Task StreamedLog_MatchesBufferedRecordsAcrossByteBoundaries(
            ValidSha1 first, ValidSha1 second, MultilineMessage message, PositiveInt chunkSize)
        {
            const string date = "2026-06-15T10:20:30+09:00";
            string Record(string id, string parent, string body) =>
                string.Join("\0", id, parent, "著者", "a@b", date, "C", "c@d", date, message.Subject, body, "");

            var output = Record(first.Value, second.Value, message.FullMessage + "\r\n") +
                         Record(second.Value, "", message.FullMessage + "\r末尾");
            var bytes = Encoding.UTF8.GetBytes(output);
            var actual = new List<Commit>();
            using var stream = new CommitRecordStream((commit, _) =>
            {
                actual.Add(commit);
                return Task.CompletedTask;
            }, default);
            for (var i = 0; i < bytes.Length; i += chunkSize.Get)
            {
                var count = Math.Min(chunkSize.Get, bytes.Length - i);
#if NET10_0_OR_GREATER
                await stream.WriteAsync(bytes.AsMemory(i, count));
#else
                await stream.WriteAsync(bytes, i, count, default);
#endif
            }
            stream.EnsureComplete();

            Assert.Equal(2, actual.Count);
            Assert.Equivalent(LogParser.ParseWire(output), actual, strict: true);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void DiffParser_Merge_PreservesAllEntriesAndSumsLineCounts(
            GitRelativePath pathA,
            GitRelativePath pathB,
            NonNegativeInt addedA,
            NonNegativeInt deletedA,
            NonNegativeInt addedB,
            NonNegativeInt deletedB)
        {
            // Ensure distinct paths for dictionary merge verification.
            var p1 = "a/" + pathA.Value;
            var p2 = "b/" + pathB.Value;

            var nameStatus = string.Join("\0", new[] { "M", p1, "A", p2, "" });
            var numStat = string.Join("\0", new[]
            {
                $"{addedA.Get.ToString(CultureInfo.InvariantCulture)}\t{deletedA.Get.ToString(CultureInfo.InvariantCulture)}\t{p1}",
                $"{addedB.Get.ToString(CultureInfo.InvariantCulture)}\t{deletedB.Get.ToString(CultureInfo.InvariantCulture)}\t{p2}",
                ""
            });

            var merged = DiffParser.Merge(
                DiffParser.ParseNameStatusZ(nameStatus),
                DiffParser.ParseNumStatZ(numStat));
            var stats = new PatchStats(merged);

            Assert.Equal(2, stats.Files.Count);
            Assert.Equal(addedA.Get + addedB.Get, stats.TotalLinesAdded);
            Assert.Equal(deletedA.Get + deletedB.Get, stats.TotalLinesDeleted);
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

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void StashParser_RoundTripsIndexShaAndMessage(
            NonNegativeInt index,
            ValidSha1 sha,
            SingleLineText message)
        {
            var output = $"stash@{{{index.Get}}}\u001f{sha.Value}\u001f2026-06-15T10:00:00+09:00\u001f{message.Value}\0";
            var stashes = StashParser.Parse(output);

            Assert.Single(stashes);
            Assert.Equal(index.Get, stashes[0].Index);
            Assert.Equal(new ObjectId(sha.Value), stashes[0].Id);
            Assert.Equal(message.Value, stashes[0].Message);
        }

        private static void AssertLogFraming<T>(string input, int fieldCount, Func<string, IReadOnlyList<T>> parse)
        {
            int terminators = input.Count(c => c == '\0');
            if (input.Length > 0 && (input[input.Length - 1] != '\0' || terminators % fieldCount != 0))
            {
                Assert.Throws<InvalidDataException>(() => parse(input));
                return;
            }

            Assert.NotNull(parse(input));
        }

        [Property]
        public void AllParsers_NeverCrashOnArbitraryStrings(NonNull<string> arbitraryInput)
        {
            var input = arbitraryInput.Get;

            Assert.NotNull(StatusPorcelainV2Parser.Parse(input));
            Assert.NotNull(LogParser.Parse(input));
            AssertLogFraming(input, 10, LogParser.ParseWire);
            AssertLogFraming(input, 4, LogParser.ParseSummaries);
            Assert.NotNull(TreeParser.ParseBlobs(input));
            Assert.NotNull(DiffParser.ParseRawZ(input));
            _ = Operations.GitVersionCommand.ParseVersion(input);
            Assert.NotNull(RefParser.ParseBranches(input));
            Assert.NotNull(RefParser.ParseTags(input));
            Assert.NotNull(RefParser.ParseTagWire(input));
            Assert.NotNull(DiffParser.ParseNameStatusZ(input));
            Assert.NotNull(DiffParser.ParseNumStatZ(input));
            Assert.NotNull(StashParser.Parse(input));
            Assert.NotNull(ConfigParser.ParseNullDelimited(input));
            Assert.NotNull(RemoteParser.Parse(input));
            Assert.NotNull(RemoteParser.ParseReferences(input));
            _ = RemoteParser.ParseTrackingTarget(input, null);
            Assert.NotNull(CountObjectsParser.Parse(input));
            Assert.NotNull(CatFileBatchParser.Parse(Encoding.UTF8.GetBytes(input), new[] { "a.txt", "b.txt" }));
            Assert.NotNull(BlameParser.Parse(input));
            Assert.NotNull(SubmoduleParser.Parse(input));
            Assert.NotNull(WorktreeParser.Parse(input));
            _ = GitProgressParser.TryParse(input, out _);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void CatFileBatchParser_RoundTripsBinaryPayloadsAndMissingEntries(
            ValidSha1 sha1,
            ValidSha1 sha2,
            byte[] payload1,
            byte[] payload2)
        {
            var data1 = payload1 ?? Array.Empty<byte>();
            var data2 = payload2 ?? Array.Empty<byte>();

            using var ms = new MemoryStream();
            void WriteAscii(string text)
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                ms.Write(bytes, 0, bytes.Length);
            }

            WriteAscii($"{sha1.Value.ToLowerInvariant()} blob {data1.Length.ToString(CultureInfo.InvariantCulture)}\n");
            ms.Write(data1, 0, data1.Length);
            ms.WriteByte((byte)'\n');

            WriteAscii("v1:missing.bin missing\n");

            WriteAscii($"{sha2.Value.ToLowerInvariant()} blob {data2.Length.ToString(CultureInfo.InvariantCulture)}\n");
            ms.Write(data2, 0, data2.Length);
            ms.WriteByte((byte)'\n');

            var keys = new[] { "file1.bin", "missing.bin", "file2.bin" };
            var parsed = CatFileBatchParser.Parse(ms.ToArray(), keys);

            Assert.Equal(3, parsed.Count);
            Assert.Equal(data1, parsed["file1.bin"]);
            Assert.Null(parsed["missing.bin"]);
            Assert.Equal(data2, parsed["file2.bin"]);
        }

        [Property]
        public void CountObjectsParser_RoundTripsStorageStats(
            NonNegativeInt looseCount,
            NonNegativeInt looseSize,
            NonNegativeInt inPack,
            NonNegativeInt packs)
        {
            var output =
                $"count: {looseCount.Get.ToString(CultureInfo.InvariantCulture)}\n" +
                $"size: {looseSize.Get.ToString(CultureInfo.InvariantCulture)}\n" +
                $"in-pack: {inPack.Get.ToString(CultureInfo.InvariantCulture)}\n" +
                $"packs: {packs.Get.ToString(CultureInfo.InvariantCulture)}\n" +
                "size-pack: 100\nprune-packable: 1\ngarbage: 2\nsize-garbage: 3\n";

            var stats = CountObjectsParser.Parse(output);

            Assert.Equal(looseCount.Get, stats.LooseObjectCount);
            Assert.Equal(looseSize.Get, stats.LooseSizeKilobytes);
            Assert.Equal(inPack.Get, stats.PackedObjectCount);
            Assert.Equal(packs.Get, stats.PackCount);
            Assert.Equal(100, stats.PackSizeKilobytes);
            Assert.Equal(1, stats.PrunePackableCount);
            Assert.Equal(2, stats.GarbageCount);
            Assert.Equal(3, stats.GarbageSizeKilobytes);
        }
    }
}
