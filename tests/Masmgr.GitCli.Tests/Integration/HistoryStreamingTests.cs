using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class HistoryStreamingTests
    {
        [Fact]
        public async Task StreamedHistory_MatchesBufferedVerbatimMessages()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var options = new CommitOptions { AllowEmptyCommit = true, PrettifyMessage = false };
            var messages = new[] { "first\r\n\r\nbody\r\n", "second\n\n終\rline\n\n", "last\r\n\r\n" + new string('字', 40000) };
            foreach (var message in messages)
            {
                await repo.CommitAsync(message, options: options);
            }

            var buffered = await repo.Commits.GetRecentAsync(messages.Length);
            Assert.Equal(Enumerable.Reverse(messages), buffered.Select(commit => commit.Message));
            var index = 0;
            await foreach (var commit in repo.Commits.StreamAsync())
            {
                Assert.Equal(buffered[index].Id, commit.Id);
                Assert.Equal(buffered[index].MessageShort, commit.MessageShort);
                Assert.Equal(buffered[index].Message, commit.Message);
                index++;
            }
            Assert.Equal(buffered.Count, index);
        }

        [Fact]
        public async Task StreamedHistory_PreservesSeparatorsAndReportsInvalidRevisions()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await foreach (var _ in repo.Commits.StreamAsync())
            {
                Assert.Fail("Unborn HEAD should yield no commits.");
            }

            File.WriteAllText(Path.Combine(temp.Path, "topic"), "content");
            await repo.StageAllAsync();
            const string message = "subject\u001ftext\n\n<<<MASMGR_GITCLI_COMMIT_END>>>\n\ntail\u001fend";
            await repo.CommitAsync(message, TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            Assert.Equal(message + "\n", Assert.Single(await repo.Commits.QueryByAsync()).Message);
            var messages = new List<string>();
            await foreach (var commit in repo.Commits.StreamAsync())
            {
                messages.Add(commit.Message);
            }

            Assert.Equal(message + "\n", Assert.Single(messages));
            await Assert.ThrowsAnyAsync<GitException>(async () =>
            {
                await foreach (var _ in repo.Commits.StreamAsync(new LogOptions { IncludeReachableFrom = "missing" })) { }
            });
        }

        [Fact]
        public async Task HistoryStream_PreservesMultilineMessagesAndSupportsEarlyExit()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var binaryPayload = new byte[] { 0x00, 0xFF, 0x0A, 0x0D, 0x7F, 0x42, 0x00 };
            File.WriteAllBytes(Path.Combine(temp.Path, "blob.bin"), binaryPayload);
            await repo.StageAllAsync();
            await repo.CommitAsync("Commit 1\n\nBody line 1", sig, sig);

            File.WriteAllText(Path.Combine(temp.Path, "two.txt"), "two");
            await repo.StageAllAsync();
            await repo.CommitAsync("Commit 2\n\nBody line 2", sig, sig);

            File.WriteAllText(Path.Combine(temp.Path, "three.txt"), "three");
            await repo.StageAllAsync();
            await repo.CommitAsync("Commit 3", sig, sig);

            // StreamAsync yields commits lazily with multiline messages preserved
            var streamed = new List<Commit>();
            await foreach (var c in repo.Commits.StreamAsync())
            {
                streamed.Add(c);
            }

            Assert.Equal(3, streamed.Count);
            Assert.Equal("Commit 3", streamed[0].MessageShort);
            Assert.Contains("Body line 2", streamed[1].Message);
            Assert.Contains("Body line 1", streamed[2].Message);

            // Early break terminates enumeration cleanly
            var firstOnly = new List<Commit>();
            await foreach (var c in repo.Commits.StreamAsync())
            {
                firstOnly.Add(c);
                break;
            }

            Assert.Single(firstOnly);
            Assert.Equal(streamed[0].Id, firstOnly[0].Id);
        }
    }
}
