using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class FileContentCommandTests
    {
        [Fact]
        public async Task FileBytes_OwnTheirBufferAcrossExecutorReuse()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var shared = new byte[] { 1, 2 };
            recorder.BinaryOutputs["cat-file"] = shared;
            var repo = recorder.CreateRepository(temp.Path);

            var first = await repo.Objects.ReadFileBytesAsync("HEAD", "one");
            shared[0] = 9;
            var second = await repo.Objects.ReadFileBytesAsync("HEAD", "two");

            Assert.Equal(new byte[] { 1, 2 }, first);
            Assert.Equal(new byte[] { 9, 2 }, second);
            second![1] = 99;
            Assert.Equal(2, shared[1]);
            Assert.Equal(2, recorder.Requests.Count);
        }

        [Theory]
        [InlineData("fatal: invalid object name 'missing'.")]
        [InlineData("fatal: Not a valid object name HEAD:file")]
        [InlineData("fatal: path 'file' does not exist in 'HEAD'")]
        [InlineData("fatal: path 'file' exists on disk, but not in 'HEAD'")]
        public async Task DirectReads_TreatMissingObjectsAsAbsent(string diagnostic)
        {
            using var temp = new Integration.TempDirectory();
            var repo = new RecordingGitCommandExecutor(128, stderr: diagnostic).CreateRepository(temp.Path);

            Assert.Null(await repo.Objects.ReadFileBytesAsync("HEAD", "file"));
            Assert.Null(await repo.Objects.ReadFileTextAsync("HEAD", "file"));
            Assert.False(await repo.Objects.CopyFileToStreamAsync("HEAD", "file", Stream.Null));
        }

        [Fact]
        public async Task DirectReads_RejectDirectories()
        {
            using var temp = new Integration.TempDirectory();
            var repo = new RecordingGitCommandExecutor(128, stderr: "fatal: git cat-file HEAD:src: bad file").CreateRepository(temp.Path);

            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadFileBytesAsync("HEAD", "src"));
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadFileTextAsync("HEAD", "src"));
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.CopyFileToStreamAsync("HEAD", "src", Stream.Null));
        }

        [Theory]
        [InlineData(128, "fatal: broken object store")]
        [InlineData(1, "fatal: invalid object name 'missing'.")]
        public async Task DirectReads_PropagateOtherFailures(int exitCode, string diagnostic)
        {
            using var temp = new Integration.TempDirectory();
            var repo = new RecordingGitCommandExecutor(exitCode, stderr: diagnostic).CreateRepository(temp.Path);

            var error = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Objects.ReadFileBytesAsync("HEAD", "file"));
            Assert.Equal(diagnostic, error.StandardError);
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Objects.ReadFileTextAsync("HEAD", "file"));
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Objects.CopyFileToStreamAsync("HEAD", "file", Stream.Null));
        }
    }
}
