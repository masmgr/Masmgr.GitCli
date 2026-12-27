using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class ArgumentValidationTests
    {
        private const string InvalidPath = "sample.txt\0other";

        [Fact]
        public void CommandRequest_SnapshotsEnvironmentIncludingRemovals()
        {
            var variables = new Dictionary<string, string?> { ["GIT_DIR"] = "original", ["GIT_INDEX_FILE"] = null };
            var request = new GitCommandRequest(new[] { "status" }, environmentVariables: variables);
            variables.Clear();

            Assert.Equal("original", request.EnvironmentVariables!["GIT_DIR"]);
            Assert.Null(request.EnvironmentVariables["GIT_INDEX_FILE"]);
            var environment = Assert.IsAssignableFrom<IDictionary<string, string?>>(request.EnvironmentVariables);
            Assert.Throws<NotSupportedException>(() => environment["GIT_DIR"] = "changed");
        }

        [Fact]
        public void CommandRequest_KeepsValidatedArgumentsAndAllowsEmptyValues()
        {
            var args = new[] { "config", "example.key", "" };
            var request = new GitCommandRequest(args);
            args[2] = InvalidPath;

            Assert.Equal("", request.Arguments[2]);
            Assert.Throws<ArgumentException>(() => new GitCommandRequest(args));
            Assert.Throws<ArgumentException>(() => new GitCommandRequest(new[] { "status", null! }));
            Assert.Throws<ArgumentException>(() => new GitCommandRequest(new[] { "status" }, InvalidPath));
        }

        [Fact]
        public async Task InvalidOptions_AreRejectedBeforeCreatingDirectoriesOrInspectingHead()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var directory = Path.Combine(temp.Path, "unused");
            var output = Path.Combine(directory, "out.zip");
            await Assert.ThrowsAsync<ArgumentException>(() => GitRepository.InitAsync(directory,
                new InitOptions { InitialBranchName = InvalidPath }, new GitRepositoryOptions { CommandExecutor = recorder }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ExportArchiveAsync(
                "HEAD", output, new ArchiveOptions { Prefix = InvalidPath }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ExportArchiveAsync(
                "HEAD", output, new ArchiveOptions { PathSpec = new[] { "valid", InvalidPath } }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.MergeAsync("main", options: new MergeOptions { Message = InvalidPath }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.RebaseAsync("main", new RebaseOptions { Onto = InvalidPath }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Network.PullAsync("origin", InvalidPath));
            Assert.False(Directory.Exists(directory));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task InvalidPaths_AreRejectedBeforeAnyCommand()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var paths = new[] { "valid", InvalidPath };

            await Assert.ThrowsAsync<ArgumentException>(() => repo.StageAsync(InvalidPath));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.UnstageAsync(paths));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Index.RemoveAsync(paths));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Index.MoveAsync("valid", InvalidPath));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.CheckoutPathsAsync("HEAD", paths));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.GetFileStatusAsync(InvalidPath));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.BlameAsync(InvalidPath));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ReadFileBytesAsync("HEAD", InvalidPath));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ReadFileTextAsync("HEAD", InvalidPath));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.CopyFileToStreamAsync("HEAD", InvalidPath, Stream.Null));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ReadFilesBatchAsync("HEAD", paths));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.ExecuteRawAsync(new[] { "log", InvalidPath }));
            Assert.Empty(recorder.Requests);
        }

        [Theory]
        [InlineData("/")]
        [InlineData("\\\\")]
        [InlineData("/\\/\u3000")]
        public async Task EmptyNormalizedTreePaths_AreRejectedBeforeGitOrDirectoryCreation(string path)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var objects = recorder.CreateRepository(temp.Path).Objects;
            var paths = new[] { "file", path };
            var directory = Path.Combine(temp.Path, "export");
            var archive = Path.Combine(directory, "tree.zip");

            await Assert.ThrowsAsync<ArgumentException>("subPath", () => objects.ListTreeAsync("HEAD", path));
            await Assert.ThrowsAsync<ArgumentException>("filePath", () => objects.ReadFileTextAsync("HEAD", path));
            await Assert.ThrowsAsync<ArgumentException>("filePath", () => objects.ReadFileBytesAsync("HEAD", path));
            await Assert.ThrowsAsync<ArgumentException>("filePath", () => objects.CopyFileToStreamAsync("HEAD", path, Stream.Null));
            await Assert.ThrowsAsync<ArgumentException>("filePaths", () => objects.ReadFilesBatchAsync("HEAD", paths));
            await Assert.ThrowsAsync<ArgumentException>("PathSpec", () => objects.ExportArchiveAsync("HEAD", archive,
                new ArchiveOptions { PathSpec = paths }));
            Assert.False(Directory.Exists(directory));
            Assert.Empty(recorder.Requests);
        }

        public static TheoryData<string?> InvalidPathEntries => new() { null, "", " ", InvalidPath };

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Stage_RejectsInvalidPathEntryBeforeExecution(string? invalid) =>
            AssertInvalidPathEntryAsync(invalid, (repo, paths) => repo.StageAsync(paths));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Unstage_RejectsInvalidPathEntryBeforeExecution(string? invalid) =>
            AssertInvalidPathEntryAsync(invalid, (repo, paths) => repo.UnstageAsync(paths));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task ReadFilesBatch_RejectsInvalidPathEntryBeforeExecution(string? invalid) =>
            AssertInvalidPathEntryAsync(invalid, (repo, paths) => repo.Objects.ReadFilesBatchAsync("HEAD", paths));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task QueryCommits_RejectsInvalidPathEntryBeforeExecution(string? invalid) =>
            AssertInvalidPathEntryAsync(invalid, (repo, paths) => repo.Commits.QueryByAsync(new LogOptions { PathSpec = paths }));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task RetrieveStatus_RejectsInvalidPathEntryBeforeExecution(string? invalid) =>
            AssertInvalidPathEntryAsync(invalid, (repo, paths) => repo.RetrieveStatusAsync(new StatusOptions { PathSpec = paths }));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task GetSnapshot_RejectsInvalidPathEntryBeforeExecution(string? invalid) =>
            AssertInvalidPathEntryAsync(invalid, (repo, paths) => repo.GetSnapshotAsync(new StatusOptions { PathSpec = paths }));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Clean_RejectsInvalidPathEntryBeforeExecution(string? invalid) =>
            AssertInvalidPathEntryAsync(invalid, (repo, paths) => repo.Maintenance.CleanAsync(new CleanOptions { PathSpec = paths }));

        [Theory]
        [MemberData(nameof(InvalidPathEntries))]
        public Task Compare_RejectsInvalidPathEntryBeforeExecution(string? invalid) =>
            AssertInvalidPathEntryAsync(invalid, (repo, paths) => repo.Diff.CompareAsync(options: new DiffOptions { PathSpec = paths }));

        private static async Task AssertInvalidPathEntryAsync(string? invalid, Func<GitRepository, string[], Task> execute)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var paths = new[] { "valid", invalid! };

            await Assert.ThrowsAsync<ArgumentException>(() => execute(repo, paths));
            Assert.Empty(recorder.Requests);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\t")]
        public async Task BlankTargets_CannotSelectTheDefaultRevision(string target)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAsync<ArgumentException>(() => repo.ResetAsync(ResetMode.Hard, target));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Branches.AddAsync("topic", target, allowOverwrite: true));
            var tag = new TagOptions { Target = target, Force = true };
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Tags.AddAsync("release", tag));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Tags.AddAnnotatedAsync("release", "tag", options: tag));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.CheckoutAsync("topic", new CheckoutOptions { CreateBranch = true, StartPoint = target }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Worktrees.AddAsync("other", target));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.RebaseAsync("main", new RebaseOptions { Onto = target }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.BlameAsync("file", new BlameOptions { RevisionSpec = target }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Diff.CompareAsync(target, "HEAD"));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Diff.ComparePatchAsync("HEAD", target));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Commits.QueryByAsync(new LogOptions { IncludeReachableFrom = target }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Commits.QuerySummariesAsync(new LogOptions { ExcludeReachableFrom = target }));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task BlankOptions_AreRejectedBeforeSideEffects()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var options = new GitRepositoryOptions { CommandExecutor = recorder };
            var repo = recorder.CreateRepository(temp.Path);
            var destination = Path.Combine(temp.Path, "unused");
            await Assert.ThrowsAsync<ArgumentException>(() => GitRepository.InitAsync(destination, new InitOptions { InitialBranchName = "" }, options));
            await Assert.ThrowsAsync<ArgumentException>(() => GitRepository.CloneAsync("source", destination, new CloneOptions { BranchName = " " }, options));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Worktrees.AddAsync(destination, options: new WorktreeAddOptions { NewBranchName = "" }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Maintenance.PruneAsync(new PruneOptions { Expire = "" }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Maintenance.GcAsync(new GcOptions { PruneExpire = " " }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.MergeAsync("main", options: new MergeOptions { Message = " " }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Stashes.AddAsync(""));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Commits.QueryByAsync(new LogOptions { AuthorPattern = " " }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Diff.CompareAsync(options: new DiffOptions { DiffFilter = "" }));
            Assert.False(Directory.Exists(destination));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task EmptyFilters_CannotExpandTheScopeOfACommand()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var empty = Array.Empty<string>();
            var directory = Path.Combine(temp.Path, "unused");
            var archive = Path.Combine(directory, "out.zip");

            Assert.Empty(await repo.Maintenance.CleanAsync(new CleanOptions { PathSpec = empty, IncludeIgnored = true }));
            Assert.Empty(repo.Maintenance.Clean(new CleanOptions { PathSpec = empty, DryRun = true }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.RetrieveStatusAsync(new StatusOptions { PathSpec = empty }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.GetSnapshotAsync(new StatusOptions { PathSpec = empty }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Commits.QueryByAsync(new LogOptions { PathSpec = empty }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Diff.CompareAsync(options: new DiffOptions { PathSpec = empty }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Network.FetchAsync("origin", new FetchOptions { RefSpecs = empty }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ExportArchiveAsync("HEAD", archive, new ArchiveOptions { PathSpec = empty }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ExportArchiveAsync("HEAD", archive, new ArchiveOptions { PathSpec = new[] { "/" } }));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ExportArchiveAsync("HEAD", archive, new ArchiveOptions { Prefix = " " }));
            Assert.False(Directory.Exists(directory));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task InvalidEnumValues_AreRejectedBeforeSideEffects()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var strategy = (FastForwardStrategy)42;
            const ConfigurationLevel level = (ConfigurationLevel)42;

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.MergeAsync("topic", options: new MergeOptions { FastForwardStrategy = strategy }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Network.PullAsync(options: new PullOptions { FastForwardStrategy = strategy }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Config.SetAsync("user.name", "Alice", level));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Config.GetAsync("user.name", level));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Config.ListAsync(level));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Config.UnsetAsync("user.name", level));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Diff.CompareAsync(options: new DiffOptions { RenameDetection = (RenameDetectionMode)42 }));
            var subdir = Path.Combine(temp.Path, "unused");
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Objects.ExportArchiveAsync(
                "HEAD", Path.Combine(subdir, "out.zip"), new ArchiveOptions { Format = (ArchiveFormat)42 }));
            Assert.False(Directory.Exists(subdir));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task InvalidNumericOptions_AreRejectedBeforeAnyCommand()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Commits.QueryByAsync(new LogOptions { MaxCount = -1 }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Commits.QuerySummariesAsync(new LogOptions { Skip = -1 }));
            await using var log = repo.Commits.StreamAsync(new LogOptions { MaxCount = -1 }).GetAsyncEnumerator();
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => log.MoveNextAsync().AsTask());
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Diff.ComparePatchAsync(options: new DiffOptions { ContextLines = -1 }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.CherryPickAsync("HEAD", options: new CherryPickOptions { MainlineParentNumber = 0 }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.RevertAsync("HEAD", options: new RevertOptions { MainlineParentNumber = -1 }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.BlameAsync("file", new BlameOptions { StartLine = 0 }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.BlameAsync("file", new BlameOptions { StartLine = 3, EndLine = 2 }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repo.Stashes.RemoveAsync(-1));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => GitRepository.CloneAsync("source", temp.Path,
                new CloneOptions { Depth = 0 }, new GitRepositoryOptions { CommandExecutor = recorder }));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task ZeroCountsAndLeadingDashes_AreStillValid()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            await repo.StageAsync("-literal");
            Assert.Equal(new[] { "--literal-pathspecs", "add", "--", "-literal" }, Assert.Single(recorder.TakeRequests()).Arguments);

            await repo.StageByPathSpecAsync("*.txt");
            await repo.Commits.QueryByAsync(new LogOptions { MaxCount = 0, Skip = 0 });
            await repo.Diff.ComparePatchAsync(options: new DiffOptions { ContextLines = 0 });

            Assert.Equal(new[] { "add", "--", "*.txt" }, recorder.SingleRequest("add").Arguments);
            var log = recorder.SingleRequest("log").Arguments;
            Assert.Contains("--max-count=0", log);
            Assert.Contains("--skip=0", log);
            Assert.Contains("-U0", recorder.SingleRequest("diff").Arguments);
        }
    }
}
