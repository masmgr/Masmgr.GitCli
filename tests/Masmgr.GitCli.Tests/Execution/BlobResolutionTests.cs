using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class BlobResolutionTests
    {
        private const string PathWithLineBreak = "a\nb";

        [Theory]
        [InlineData(40)]
        [InlineData(64)]
        public async Task ResolvedPath_RequiresTheRequestedBlobId(int width)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor.Streaming();
            var id = new string('a', width);
            var other = new string('b', width);
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, id + "\n", "", TimeSpan.Zero);
            recorder.CommandResults["cat-file"] = new GitCommandResult(0, $"{other} blob 5\nwrong\n", "", TimeSpan.Zero);
            var objects = recorder.CreateRepository(temp.Path).Objects;

            await Assert.ThrowsAsync<InvalidDataException>(() => objects.ReadFileTextAsync("HEAD", PathWithLineBreak));
            Assert.Equal(new[] { "rev-parse", "--verify", "--quiet", "HEAD:" + PathWithLineBreak },
                recorder.SingleRequest("rev-parse").Arguments);
            Assert.Equal(id + "\n", recorder.SingleRequest("cat-file").StandardInput);
            await Assert.ThrowsAsync<InvalidDataException>(() => objects.ReadFileBytesAsync("HEAD", PathWithLineBreak));
            await Assert.ThrowsAsync<InvalidDataException>(() => objects.ReadFilesBatchAsync("HEAD", new[] { PathWithLineBreak }));

            recorder.CommandResults["cat-file"] = new GitCommandResult(0, $"{id} blob 2\nok\n", "", TimeSpan.Zero);
            Assert.Equal("ok", await objects.ReadFileTextAsync("HEAD", PathWithLineBreak));
        }

        [Theory]
        [InlineData("")]
        [InlineData("bad-id\n")]
        [InlineData("0123456789012345678901234567890123456789\nextra\n")]
        public async Task ResolvedPath_RejectsMalformedIdBeforeReadingTheBlob(string output)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor.Streaming();
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, output, "", TimeSpan.Zero);

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                recorder.CreateRepository(temp.Path).Objects.ReadFileBytesAsync("HEAD", PathWithLineBreak));
            Assert.Equal("rev-parse", Assert.Single(recorder.Requests).CommandName());
        }

        [Fact]
        public async Task ResolvedPath_ReturnsNullForAnAbsentPathOrMissingObject()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor.Streaming();
            var objects = recorder.CreateRepository(temp.Path).Objects;
            recorder.CommandResults["rev-parse"] = new GitCommandResult(1, "", "", TimeSpan.Zero);
            Assert.Null(await objects.ReadFileTextAsync("HEAD", PathWithLineBreak));
            Assert.Equal("rev-parse", Assert.Single(recorder.Requests).CommandName());

            var id = new string('a', 40);
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, id, "", TimeSpan.Zero);
            recorder.CommandResults["cat-file"] = new GitCommandResult(0, id + " missing\n", "", TimeSpan.Zero);
            Assert.Null(await objects.ReadFileBytesAsync("HEAD", PathWithLineBreak));
        }
    }
}
