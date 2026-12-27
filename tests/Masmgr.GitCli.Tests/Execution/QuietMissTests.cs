using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class QuietMissTests
    {
        [Theory]
        [InlineData("main..topic", "partial", "")]
        [InlineData("main..topic", "range", "warning")]
        [InlineData("topic", "range", "")]
        public async Task ExitOne_OnlyAcceptsACompleteRangeForARangeRequest(string revision, string output, string error)
        {
            using var temp = new Integration.TempDirectory();
            var id = new string('a', 40);
            var stdout = output == "range" ? $"{id}\n^{id}\n" : $"{id}\n";
            var recorder = new RecordingGitCommandExecutor(1, stdout, error);
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAnyAsync<GitException>(() => repo.Commits.ResolveIdAsync(revision));
            Assert.Equal(new[] { "rev-parse", "--verify", "--quiet", revision + "^{commit}" },
                Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task SilentExitOne_RepresentsAnAbsentValue()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor.Streaming();
            recorder.Respond = _ => new GitCommandResult(1, "", "", TimeSpan.Zero);
            var repo = recorder.CreateRepository(temp.Path);

            Assert.Null(await repo.Config.GetAsync("user.name"));
            Assert.Null(await repo.Config.BuildSignatureAsync(DateTimeOffset.UtcNow));
            Assert.Null(await repo.Commits.ResolveIdAsync("topic"));
            Assert.Null(await repo.GetCurrentBranchNameAsync());
            Assert.Null(await repo.Objects.ReadFileBytesAsync("main", "line\nbreak"));
        }

        [Theory]
        [InlineData("partial", "")]
        [InlineData("\n", "")]
        [InlineData("", "error: unable to read repository")]
        public async Task ExitOneWithOutput_PropagatesLookupFailures(string stdout, string stderr)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor.Streaming();
            recorder.Respond = _ => new GitCommandResult(1, stdout, stderr, TimeSpan.Zero);
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAnyAsync<GitException>(() => repo.Config.GetAsync("user.name"));
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Config.BuildSignatureAsync(DateTimeOffset.UtcNow));
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Commits.ResolveIdAsync("topic"));
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Commits.LookupAsync("HEAD"));
            await Assert.ThrowsAnyAsync<GitException>(() => repo.GetCurrentBranchNameAsync());
            await Assert.ThrowsAnyAsync<GitException>(() => repo.GetHeadCommitAsync());
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Objects.ReadFileBytesAsync("main", "line\nbreak"));
            Assert.Equal(7, recorder.Requests.Count);
        }

        [Theory]
        [InlineData(".\ntrue\n", true)]
        [InlineData(".\ntrue\nunexpected\n", false)]
        [InlineData("", false)]
        public async Task RepositoryInfo_ValidatesMetadataOnAQuietHeadMiss(string metadata, bool valid)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(1);
            recorder.CommandResults["rev-parse"] = new GitCommandResult(1, metadata, "", TimeSpan.Zero);
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(0, "refs/heads/main\n", "", TimeSpan.Zero);
            var repo = recorder.CreateRepository(temp.Path, bare: true);

            if (valid)
            {
                Assert.True((await repo.GetInfoAsync()).IsHeadUnborn);
                Assert.Equal(3, recorder.Requests.Count);
            }
            else
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => repo.GetInfoAsync());
                Assert.Single(recorder.Requests);
            }
        }
    }
}
