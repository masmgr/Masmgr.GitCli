using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class BatchReadCommandTests
    {
        [Theory]
        [InlineData("\r")]
        [InlineData("\n")]
        [InlineData("\r\n")]
        public async Task FileBatch_ReadsPathsWithLineBreaksIndividuallyAndKeepsOriginalKeys(string lineBreak)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: "content");
            var repo = recorder.CreateRepository(temp.Path);
            var path = $"/dir\\a{lineBreak}b";

            var files = await repo.Objects.ReadFilesBatchAsync("HEAD", new[] { path, path });

            var request = Assert.Single(recorder.Requests);
            Assert.Equal(new[] { "cat-file", "blob", $"HEAD:dir/a{lineBreak}b" }, request.Arguments);
            Assert.Null(request.StandardInput);
            Assert.Equal(path, Assert.Single(files).Key);
            Assert.Equal(Encoding.UTF8.GetBytes("content"), files[path]);
        }

        [Fact]
        public async Task FileBatch_IndividualReadsOwnTheirBuffersEvenWhenTheExecutorReusesOne()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var shared = new byte[] { 1, 2 };
            recorder.BinaryOutputs["cat-file"] = shared;
            var repo = await GitRepository.InitAsync(temp.Path, repositoryOptions: new GitRepositoryOptions
            {
                CommandExecutor = recorder,
                MaxBatchSizeBytes = 4
            });
            recorder.TakeRequests();
            const string path = "dir/a\nb";
            const string alias = "/dir\\a\nb";

            var files = await repo.Objects.ReadFilesBatchAsync("HEAD", new[] { path, alias, path });

            Assert.Equal(2, files.Count);
            Assert.Equal(2, recorder.Requests.Count);
            files[path]![0] = 99;
            Assert.Equal(1, files[alias]![0]);
            Assert.Equal(1, shared[0]);
        }

        [Fact]
        public async Task FileBatch_IndividualReadsChargeEachDistinctKeyToTheBudget()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            recorder.BinaryOutputs["cat-file"] = new byte[] { 1, 2 };
            var repo = await GitRepository.InitAsync(temp.Path, repositoryOptions: new GitRepositoryOptions
            {
                CommandExecutor = recorder,
                MaxBatchSizeBytes = 3
            });

            var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "dir/a\nb", "/dir\\a\nb" }));
            Assert.Contains("MaxBatchSizeBytes", error.Message);
        }

        [Fact]
        public async Task BufferedExecutor_PreservesBinaryPayloadAndMissingPaths()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var output = new List<byte>(Encoding.ASCII.GetBytes(new string('a', 40) + " blob 4\r\n"));
            var contents = new byte[] { 0, 255, 13, 10 };
            output.AddRange(contents);
            output.AddRange(Encoding.ASCII.GetBytes("\nHEAD:b missing\r\n"));
            recorder.BinaryOutputs["cat-file"] = output.ToArray();
            var repo = recorder.CreateRepository(temp.Path);

            var files = await repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "a", "b" });

            Assert.Equal(contents, files["a"]);
            Assert.Null(files["b"]);
            Assert.Equal("HEAD:a\nHEAD:b\n", Assert.Single(recorder.Requests).StandardInput);
        }

        [Fact]
        public async Task BufferedExecutor_ClassifiesGitFailureBeforeParsingBatch()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(128, stderr: "fatal: broken object store");
            var repo = recorder.CreateRepository(temp.Path);
            var failure = await Assert.ThrowsAsync<Exceptions.GitException>(() =>
                repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "a" }));
            Assert.Equal("fatal: broken object store", failure.StandardError);
            Assert.Single(recorder.Requests);
        }

        [Fact]
        public async Task ReadFilesBatchAsync_EmptyInput_SkipsProcessExecution()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            var result = await repo.Objects.ReadFilesBatchAsync("HEAD", Array.Empty<string>());

            Assert.Empty(result);
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task ReadBlobsBatch_DeduplicatesIdsAndSkipsEmptyInput()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            var id = new Models.ObjectId(new string('a', 40));
            Assert.Empty(await repo.Objects.ReadBlobsBatchAsync(Array.Empty<Models.ObjectId>()));
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadBlobsBatchAsync(new[] { id, id }));
            var request = Assert.Single(recorder.Requests);
            Assert.Equal(new[] { "cat-file", "--batch", "--buffer" }, request.Arguments);
            Assert.Equal(id.Sha + "\n", request.StandardInput);
        }
    }
}
