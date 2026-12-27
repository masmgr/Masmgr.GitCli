using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class ObjectCommandTests
    {
        [Fact]
        public async Task LargePathBatch_UsesLiteralTreeQueryAndFallsBackForMissingEntries()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var paths = new List<string> { "--help", ":(glob)*", "folder\\file" };
            for (int i = 0; i < 300; i++)
            {
                paths.Add("file" + i);
            }
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadFilesBatchAsync("HEAD", paths));
            var expected = new List<string> { "--literal-pathspecs", "ls-tree", "--full-tree", "-z", "HEAD", "--" };
            paths[2] = "folder/file";
            expected.AddRange(paths);
            Assert.Equal(expected, recorder.Requests[0].Arguments);
            Assert.Equal(new[] { "cat-file", "--batch", "--buffer" }, recorder.Requests[1].Arguments);
        }

        [Fact]
        public async Task BufferedExecutor_PreservesBinaryPayloadAndMissingPaths()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var output = new List<byte>(System.Text.Encoding.ASCII.GetBytes(new string('a', 40) + " blob 4\r\n"));
            var contents = new byte[] { 0, 255, 13, 10 };
            output.AddRange(contents);
            output.AddRange(System.Text.Encoding.ASCII.GetBytes("\nHEAD:b missing\r\n"));
            recorder.BinaryOutput = output.ToArray();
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
            Assert.Equal(new[] { "cat-file", "--batch", "--buffer" }, Assert.Single(recorder.Requests).Arguments);
            Assert.Equal(id.Sha + "\n", recorder.Requests[0].StandardInput);
        }

        [Fact]
        public async Task ExportArchive_ForwardsFormatPrefixAndNormalizedPaths()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var output = Path.Combine(temp.Path, "release", "source.tar");

            await repo.Objects.ExportArchiveAsync("v1", output, new ArchiveOptions
            {
                Format = ArchiveFormat.Tar,
                Prefix = "project/",
                PathSpec = new[] { @"src\file name", "--help" }
            });

            Assert.True(Directory.Exists(Path.GetDirectoryName(output)));
            Assert.Equal(new[] { "archive", "--format=tar", "--output=" + output, "--prefix=project/",
                "v1", "--", "src/file name", "--help" }, Assert.Single(recorder.Requests).Arguments);
        }
    }
}
