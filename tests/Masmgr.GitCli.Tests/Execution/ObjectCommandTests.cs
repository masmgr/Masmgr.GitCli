using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class ObjectCommandTests
    {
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
