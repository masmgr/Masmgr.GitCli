using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FsCheck;
using FsCheck.Xunit;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;

namespace Masmgr.GitCli.Tests.Properties
{
    public class MalformedParserPropertyTests
    {
        // Random strings do not guarantee a completely empty response on every run.
        [Fact]
        public void EmptyOutput_ProducesNoRecords()
        {
            Assert.Empty(BlameParser.Parse(""));
            Assert.Empty(ConfigParser.ParseNullDelimited(""));
            Assert.Empty(DiffParser.ParseNameStatusZ(""));
            Assert.Empty(LogParser.Parse(""));
            Assert.Empty(RefParser.ParseBranches(""));
            Assert.Empty(RefParser.ParseTags(""));
            Assert.Empty(RemoteParser.Parse(""));
            Assert.Empty(StashParser.Parse(""));
            Assert.Empty(StatusPorcelainV2Parser.Parse(""));
            Assert.Empty(SubmoduleParser.Parse(""));
            Assert.Empty(WorktreeParser.Parse(""));
            Assert.False(GitProgressParser.TryParse("", out _));
        }

        [Property]
        public void RemoteProgress_RequiresPercentageTerminator(NonNegativeInt count)
        {
            int percent = count.Get % 101;
            var prefix = $"remote: Receiving objects: {percent}";
            Assert.False(GitProgressParser.TryParse(prefix, out _));
            Assert.True(GitProgressParser.TryParse(prefix + "%", out var progress));
            Assert.Equal("Receiving objects", progress!.Phase);
            Assert.Equal(percent, progress.Percentage);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void NulFields_DistinguishEmptyFromUnterminated(NullDelimitedPath path)
        {
            var input = "\0" + path.Value;
            int offset = 0;
            Assert.True(ParserPrimitives.TryReadField(input, ref offset, out var empty));
            Assert.Empty(empty);
            Assert.Equal(1, offset);
            Assert.False(ParserPrimitives.TryReadField(input, ref offset, out var incomplete));
            Assert.Empty(incomplete);
            Assert.Equal(input.Length, offset);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public async Task TruncatedLog_NeverPublishesPartialCommit(
            DamagedObjectId id, MultilineMessage message, NonNegativeInt field)
        {
            var fields = new[] { id.Original, "", "著者", "a@b", "2026-01-01T00:00:00Z",
                "C", "c@d", "2026-01-01T00:00:00Z", message.Subject, message.FullMessage };
            var record = string.Join("\0", fields) + "\0";
            var length = fields.Take(field.Get % fields.Length + 1).Sum(value => value.Length + 1);
            // Drop one field separator, or stop before or after the first terminator.
            foreach (var partial in new[] { record.Remove(length - 1, 1), id.Original, id.Original + "\0" })
            {
                var input = record + partial;
                var error = Assert.Throws<InvalidDataException>(() => LogParser.ParseWire(input));
                Assert.Contains("Truncated", error.Message);
                var published = 0;
                using var stream = new CommitRecordStream((commit, _) =>
                {
                    Assert.Equal(id.Original, commit.Id.Sha);
                    Assert.Equal(message.FullMessage, commit.Message);
                    published++;
                    return Task.CompletedTask;
                }, default);
                var bytes = Encoding.UTF8.GetBytes(input);
#if NET10_0_OR_GREATER
                await stream.WriteAsync(bytes.AsMemory());
#else
                await stream.WriteAsync(bytes, 0, bytes.Length);
#endif
                Assert.Throws<InvalidDataException>(stream.EnsureComplete);
                Assert.Equal(1, published);
            }
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public async Task Batch_RejectsWrongByteCountsAndMissingTerminators(DamagedObjectId id, byte[] bytes)
        {
            // A non-LF final byte cannot pass for a terminator when the size is one byte short.
            var payload = bytes.Concat(new byte[] { 0xff }).ToArray();
            byte[] Record(int size) => Encoding.ASCII.GetBytes($"{id.Original} blob {size}\n")
                .Concat(payload).Concat(new byte[] { 10 }).ToArray();

            var valid = Record(payload.Length);
            var keys = new[] { "file" };
            Assert.Equal(payload, CatFileBatchParser.Parse(valid, keys)["file"]);
            var ids = new List<ObjectId> { new ObjectId(id.Original) };
            foreach (var bad in new[] { Record(payload.Length - 1), Record(payload.Length + 1),
                valid.Take(valid.Length - 1).ToArray(), valid.Take(valid.Length - 2).ToArray() })
            {
                Assert.Null(CatFileBatchParser.Parse(bad, keys)["file"]);
                using var input = new MemoryStream(bad);
                await Assert.ThrowsAsync<InvalidDataException>(() =>
                    BlobBatchReader.ReadAsync(input, ids, (_, _, _) => Task.CompletedTask, default));
            }
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void BatchHeader_RejectsCorruptedIdsAndEmbeddedNul(DamagedObjectId id, NonNegativeInt size)
        {
            var header = $"{id.Original} blob {size.Get}";
            Assert.True(BlobHeaderParser.TryParse(header, null, out var parsed));
            Assert.Equal(size.Get, parsed);
            Assert.False(BlobHeaderParser.TryParse(header + "\0", null, out _));
            Assert.False(BlobHeaderParser.TryParse($"{id.Damaged} blob {size.Get}", null, out _));
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void Config_MissingValueDoesNotConsumeNextMultilineRecord(MultilineMessage message)
        {
            var entries = ConfigParser.ParseNullDelimited($"custom.flag\0custom.next\n{message.FullMessage}\0");
            Assert.Equal(2, entries.Count);
            Assert.Equal("custom.flag", entries[0].Key);
            Assert.Empty(entries[0].Value);
            Assert.Equal("custom.next", entries[1].Key);
            Assert.Equal(message.FullMessage, entries[1].Value);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void RevisionRanges_RequireCompleteIdsEvenWithAnOmittedEndpoint(DamagedObjectId id)
        {
            var first = id.Original + "\n";
            var exclusion = "^" + first;
            Assert.True(RevisionRangeParser.IsExpansion("..topic", first + exclusion));
            Assert.True(RevisionRangeParser.IsExpansion("topic..", first + exclusion));
            Assert.True(RevisionRangeParser.IsExpansion("...topic", first + first + exclusion));
            Assert.False(RevisionRangeParser.IsExpansion("topic..", first));
            Assert.False(RevisionRangeParser.IsExpansion("..topic", first + "^" + id.Damaged));
            Assert.False(RevisionRangeParser.IsExpansion("...topic", first + id.Damaged + "\n" + exclusion));
            Assert.False(RevisionRangeParser.IsExpansion("...topic", first + first + "^" + id.Damaged));
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void Head_RejectsCorruptionInEitherIdOrPeeledSuffix(DamagedObjectId id)
        {
            var peeled = new string('a', id.Original.Length);
            var valid = $"{id.Original}\n{peeled} HEAD^{{}}\n";
            Assert.Equal(peeled, RepositoryInfoParser.ParseDereferencedHead(valid).Sha);
            Assert.Throws<InvalidDataException>(() => RepositoryInfoParser.ParseDereferencedHead(id.Damaged));
            Assert.Throws<InvalidDataException>(() =>
                RepositoryInfoParser.ParseDereferencedHead($"{id.Original}\n{id.Damaged} HEAD^{{}}\n"));
            Assert.Throws<InvalidDataException>(() =>
                RepositoryInfoParser.ParseDereferencedHead(valid.Replace("HEAD", "head")));
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void Stash_BadIdAndIncompleteSelectorDoNotShiftFollowingEntries(DamagedObjectId id, SingleLineText message)
        {
            string Record(string selector, string sha) =>
                $"{selector}\u001f{sha}\u001f2026-01-01T00:00:00Z\u001f{message.Value}\0";

            var output = Record("stash@{7}", id.Damaged) + Record("stash@{7", id.Original) +
                Record("stash@{8}", id.Original);
            var entries = StashParser.Parse(output);
            Assert.Equal(new[] { 0, 8 }, entries.Select(entry => entry.Index));
            Assert.All(entries, entry => Assert.Equal(id.Original, entry.Id.Sha));
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void Submodules_SkipInvalidIdAndKeepShortestValidPath(DamagedObjectId id, GitRelativePath path)
        {
            var output = $"-{id.Damaged} {path.Value}\n-{id.Original} x\n";
            var module = Assert.Single(SubmoduleParser.Parse(output));
            Assert.Equal("x", module.Path);
            Assert.Equal(id.Original, module.CommitId.Sha);
            Assert.Equal(SubmoduleStatus.Uninitialized, module.Status);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void Worktrees_InvalidHeadDoesNotLeakStateAcrossRecords(DamagedObjectId id, GitRelativePath path)
        {
            var output = $"worktree repo.git\nbare\n\nworktree {path.Value}\nHEAD {id.Damaged}\nbranch refs/heads/topic\n\n" +
                $"worktree other\nHEAD {id.Original}\ndetached\nprunable stale\n";
            var trees = WorktreeParser.Parse(output);
            Assert.Equal(3, trees.Count);
            Assert.True(trees[0].IsBare);
            Assert.False(trees[1].IsBare);
            Assert.Null(trees[1].HeadId);
            Assert.Equal("topic", trees[1].BranchName);
            Assert.False(trees[1].IsPrunable);
            Assert.Equal(id.Original, trees[2].HeadId!.Sha);
            Assert.Null(trees[2].BranchName);
            Assert.True(trees[2].IsDetached);
            Assert.True(trees[2].IsPrunable);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void Status_MalformedTrackingHeaderDoesNotReplaceBranchName(DamagedObjectId id)
        {
            var branch = "topic-" + id.Original;
            var status = StatusPorcelainV2Parser.Parse($"# branch.head {branch}\0# branch.ab +? -?\0# branch.oid {id.Damaged}\0");
            Assert.Equal(branch, status.BranchName);
            Assert.Null(status.HeadCommitId);
            Assert.Null(status.AheadBy);
            Assert.Null(status.BehindBy);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void Remote_IncompleteFilterDoesNotReplaceFetchUrl(GitRelativePath path)
        {
            var url = "file:///" + path.Value;
            var output = $"origin\t{url} (fetch)\norigin\t{url}/bad (fetch) [blob:none\norigin\t{url}/push (push)\n";
            var remote = Assert.Single(RemoteParser.Parse(output));
            Assert.Equal(url, remote.Url);
            Assert.Equal(url + "/push", remote.PushUrl);
        }
    }
}
