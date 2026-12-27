using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;
using static Masmgr.GitCli.Tests.Execution.CommandValidation;

namespace Masmgr.GitCli.Tests.Execution
{
    public class PathValidationTests
    {
        public static TheoryData<string?> InvalidPathEntries => new() { null, "", " ", InvalidArgument };
        public static TheoryData<string> EmptyTreePaths => new() { "/", "\\\\", "/\\/\u3000" };

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Stage_RejectsInvalidPath(string? path) =>
            AssertInvalidPathAsync("path", repo => repo.StageAsync(path!));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Move_RejectsInvalidDestination(string? path) =>
            AssertInvalidPathAsync("destinationPath", repo => repo.Index.MoveAsync("valid", path!));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task GetFileStatus_RejectsInvalidPath(string? path) =>
            AssertInvalidPathAsync("path", repo => repo.GetFileStatusAsync(path!));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Blame_RejectsInvalidPath(string? path) =>
            AssertInvalidPathAsync("filePath", repo => repo.BlameAsync(path!));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        [MemberData(nameof(EmptyTreePaths))]
        public Task ReadFileBytes_RejectsInvalidPath(string? path) =>
            AssertInvalidPathAsync("filePath", repo => repo.Objects.ReadFileBytesAsync("HEAD", path!));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        [MemberData(nameof(EmptyTreePaths))]
        public Task ReadFileText_RejectsInvalidPath(string? path) =>
            AssertInvalidPathAsync("filePath", repo => repo.Objects.ReadFileTextAsync("HEAD", path!));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        [MemberData(nameof(EmptyTreePaths))]
        public Task CopyFileToStream_RejectsInvalidPath(string? path) =>
            AssertInvalidPathAsync("filePath", repo => repo.Objects.CopyFileToStreamAsync("HEAD", path!, Stream.Null));

        [Theory]
        [MemberData(nameof(EmptyTreePaths))]
        public Task ListTree_RejectsEmptyNormalizedSubpath(string path) =>
            AssertInvalidPathAsync("subPath", repo => repo.Objects.ListTreeAsync("HEAD", path));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Stage_RejectsInvalidPathEntry(string? invalid) =>
            AssertInvalidPathEntryAsync("paths", invalid, (repo, paths) => repo.StageAsync(paths));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Unstage_RejectsInvalidPathEntry(string? invalid) =>
            AssertInvalidPathEntryAsync("paths", invalid, (repo, paths) => repo.UnstageAsync(paths));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Remove_RejectsInvalidPathEntry(string? invalid) =>
            AssertInvalidPathEntryAsync("paths", invalid, (repo, paths) => repo.Index.RemoveAsync(paths));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task CheckoutPaths_RejectsInvalidPathEntry(string? invalid) =>
            AssertInvalidPathEntryAsync("paths", invalid, (repo, paths) => repo.CheckoutPathsAsync("HEAD", paths));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        [MemberData(nameof(EmptyTreePaths))]
        public Task ReadFilesBatch_RejectsInvalidPathEntry(string? invalid) =>
            AssertInvalidPathEntryAsync("filePaths", invalid, (repo, paths) => repo.Objects.ReadFilesBatchAsync("HEAD", paths));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task QueryCommits_RejectsInvalidPathEntry(string? invalid) =>
            AssertInvalidPathEntryAsync("PathSpec", invalid,
                (repo, paths) => repo.Commits.QueryByAsync(new LogOptions { PathSpec = paths }));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task RetrieveStatus_RejectsInvalidPathEntry(string? invalid) =>
            AssertInvalidPathEntryAsync("PathSpec", invalid,
                (repo, paths) => repo.RetrieveStatusAsync(new StatusOptions { PathSpec = paths }));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task GetSnapshot_RejectsInvalidPathEntry(string? invalid) =>
            AssertInvalidPathEntryAsync("PathSpec", invalid,
                (repo, paths) => repo.GetSnapshotAsync(new StatusOptions { PathSpec = paths }));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Clean_RejectsInvalidPathEntry(string? invalid) =>
            AssertInvalidPathEntryAsync("PathSpec", invalid,
                (repo, paths) => repo.Maintenance.CleanAsync(new CleanOptions { PathSpec = paths }));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Compare_RejectsInvalidPathEntry(string? invalid) =>
            AssertInvalidPathEntryAsync("PathSpec", invalid,
                (repo, paths) => repo.Diff.CompareAsync(options: new DiffOptions { PathSpec = paths }));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        [MemberData(nameof(EmptyTreePaths))]
        public async Task ExportArchive_RejectsInvalidPathBeforeDirectoryCreation(string? invalid)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var objects = recorder.CreateRepository(temp.Path).Objects;
            var directory = Path.Combine(temp.Path, "export");
            var options = new ArchiveOptions { PathSpec = new[] { "file", invalid! } };

            await Assert.ThrowsAsync<ArgumentException>("PathSpec", () =>
                objects.ExportArchiveAsync("HEAD", Path.Combine(directory, "out.zip"), options));

            Assert.False(Directory.Exists(directory));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public Task RetrieveStatus_RejectsEmptyPathFilter() =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.RetrieveStatusAsync(new StatusOptions { PathSpec = Array.Empty<string>() }));

        [Fact]
        public Task GetSnapshot_RejectsEmptyPathFilterBeforeInspectingHead() =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.GetSnapshotAsync(new StatusOptions { PathSpec = Array.Empty<string>() }));

        [Fact]
        public Task QueryCommits_RejectsEmptyPathFilter() =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Commits.QueryByAsync(new LogOptions { PathSpec = Array.Empty<string>() }));

        [Fact]
        public Task Compare_RejectsEmptyPathFilter() =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Diff.CompareAsync(options: new DiffOptions { PathSpec = Array.Empty<string>() }));

        [Fact]
        public async Task Clean_EmptyPathFilterSkipsExecution()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var maintenance = recorder.CreateRepository(temp.Path).Maintenance;

            Assert.Empty(await maintenance.CleanAsync(new CleanOptions { PathSpec = Array.Empty<string>(), IncludeIgnored = true }));
            Assert.Empty(maintenance.Clean(new CleanOptions { PathSpec = Array.Empty<string>(), DryRun = true }));
            Assert.Empty(recorder.Requests);
        }

        private static Task AssertInvalidPathEntryAsync(string parameter, string? invalid, Func<GitRepository, string[], Task> execute) =>
            AssertInvalidPathAsync(parameter, repo => execute(repo, new[] { "valid", invalid! }));

        private static Task AssertInvalidPathAsync(string parameter, Func<GitRepository, Task> execute) =>
            AssertRejectedAsync<ArgumentException>(execute, parameter);
    }
}
