using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class ObjectCommandTests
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
        public async Task ListTree_NormalizesAndPassesTheSubPathLiterally()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Objects.ListTreeAsync("HEAD", "/:(glob)dir\\file");

            var request = Assert.Single(recorder.Requests);
            Assert.Equal(new[] { "--literal-pathspecs", "ls-tree", "-r", "--name-only", "-z", "HEAD", "--", ":(glob)dir/file" },
                request.Arguments);
        }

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
        public async Task MultiChunkLookup_RejectsInvalidTreeIdBeforeReadingAnyBlobs()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: "invalid-id\n");
            var paths = Enumerable.Range(0, 256).Select(i => new string('x', 110) + i);
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadFilesBatchAsync("HEAD", paths));
            Assert.Equal("rev-parse", Assert.Single(recorder.Requests).CommandName());
        }

        [Fact]
        public async Task MultiChunkFallback_UsesTheSameTreeForEveryPath()
        {
            using var temp = new Integration.TempDirectory();
            var tree = new string('a', 40);
            var prefix = new string('x', 110);
            var paths = Enumerable.Range(0, 256).Select(i => prefix + i).ToList();
            var recorder = new RecordingGitCommandExecutor();
            var missing = string.Concat(paths.Select(p => tree + ":" + p + " missing\n"));
            recorder.CommandResults["cat-file"] = new GitCommandResult(0, missing, "", TimeSpan.Zero);
            recorder.CommandResults["rev-parse"] = new GitCommandResult(0, tree + "\n", "", TimeSpan.Zero);
            var files = await recorder.CreateRepository(temp.Path).Objects.ReadFilesBatchAsync("HEAD", paths);

            Assert.Equal(paths.Count, files.Count);
            Assert.All(files.Values, Assert.Null);
            Assert.Collection(recorder.Requests,
                request => Assert.Equal(new[] { "rev-parse", "--verify", "HEAD^{tree}" }, request.Arguments),
                request => Assert.Equal(tree, request.Arguments[4]),
                request => Assert.Equal(string.Concat(paths.Select(p => tree + ":" + p + "\n")), request.StandardInput));
        }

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
            Assert.Collection(recorder.Requests,
                tree => Assert.Equal(expected, tree.Arguments),
                batch => Assert.Equal(new[] { "cat-file", "--batch", "--buffer" }, batch.Arguments));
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
