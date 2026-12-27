using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using FsCheck;
using FsCheck.Xunit;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;

namespace Masmgr.GitCli.Tests.Properties
{
    public class HistoryParserPropertyTests
    {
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
    }
}
