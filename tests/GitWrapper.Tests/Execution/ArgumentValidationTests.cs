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
        private const ConfigurationLevel InvalidLevel = (ConfigurationLevel)42;
        private const string InvalidArgument = "sample.txt\0other";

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
            args[2] = InvalidArgument;

            Assert.Equal("", request.Arguments[2]);
            Assert.Throws<ArgumentException>(() => new GitCommandRequest(args));
            Assert.Throws<ArgumentException>(() => new GitCommandRequest(new[] { "status", null! }));
            Assert.Throws<ArgumentException>(() => new GitCommandRequest(new[] { "status" }, InvalidArgument));
        }

        [Fact]
        public Task ExecuteRaw_RejectsEmbeddedNulls() =>
            AssertRejectedAsync<ArgumentException>(repo => repo.ExecuteRawAsync(new[] { "log", InvalidArgument }));

        [Theory]
        [InlineData("")]
        [InlineData(InvalidArgument)]
        public async Task Init_RejectsInvalidBranchBeforeDirectoryCreation(string branch)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var destination = Path.Combine(temp.Path, "unused");
            var options = new GitRepositoryOptions { CommandExecutor = recorder };

            await Assert.ThrowsAsync<ArgumentException>(() =>
                GitRepository.InitAsync(destination, new InitOptions { InitialBranchName = branch }, options));
            Assert.False(Directory.Exists(destination));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public Task Clone_RejectsBlankBranch() =>
            AssertInvalidCloneAsync<ArgumentException>(new CloneOptions { BranchName = " " });

        [Fact]
        public Task Clone_RejectsZeroDepth() =>
            AssertInvalidCloneAsync<ArgumentOutOfRangeException>(new CloneOptions { Depth = 0 });

        private static async Task AssertInvalidCloneAsync<TException>(CloneOptions options) where TException : ArgumentException
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var destination = Path.Combine(temp.Path, "unused");
            var settings = new GitRepositoryOptions { CommandExecutor = recorder };

            await Assert.ThrowsAsync<TException>(() => GitRepository.CloneAsync("source", destination, options, settings));
            Assert.False(Directory.Exists(destination));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task AddWorktree_RejectsBlankBranchBeforeDirectoryCreation()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var destination = Path.Combine(temp.Path, "unused");

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.Worktrees.AddAsync(destination, options: new WorktreeAddOptions { NewBranchName = "" }));
            Assert.False(Directory.Exists(destination));
            Assert.Empty(recorder.Requests);
        }

        [Theory]
        [InlineData(" ")]
        [InlineData(InvalidArgument)]
        public Task ExportArchive_RejectsInvalidPrefixBeforeDirectoryCreation(string prefix) =>
            AssertInvalidArchiveAsync<ArgumentException>(new ArchiveOptions { Prefix = prefix });

        [Fact]
        public Task ExportArchive_RejectsEmptyPathFilterBeforeDirectoryCreation() =>
            AssertInvalidArchiveAsync<ArgumentException>(new ArchiveOptions { PathSpec = Array.Empty<string>() });

        [Fact]
        public Task ExportArchive_RejectsRootOnlyPathFilterBeforeDirectoryCreation() =>
            AssertInvalidArchiveAsync<ArgumentException>(new ArchiveOptions { PathSpec = new[] { "/" } });

        [Fact]
        public Task ExportArchive_RejectsUnknownFormatBeforeDirectoryCreation() =>
            AssertInvalidArchiveAsync<ArgumentOutOfRangeException>(new ArchiveOptions { Format = (ArchiveFormat)42 });

        private static async Task AssertInvalidArchiveAsync<TException>(ArchiveOptions options) where TException : ArgumentException
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var directory = Path.Combine(temp.Path, "unused");
            var output = Path.Combine(directory, "out.zip");

            await Assert.ThrowsAsync<TException>(() => repo.Objects.ExportArchiveAsync("HEAD", output, options));
            Assert.False(Directory.Exists(directory));
            Assert.Empty(recorder.Requests);
        }

        public static TheoryData<string> InvalidTargets => new() { "", "   ", "\t", InvalidArgument };

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task Reset_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.ResetAsync(ResetMode.Hard, target));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task AddBranch_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Branches.AddAsync("topic", target, allowOverwrite: true));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task AddTag_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Tags.AddAsync("release", new TagOptions { Target = target, Force = true }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task AddAnnotatedTag_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Tags.AddAnnotatedAsync("release", "tag", options: new TagOptions { Target = target, Force = true }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task Checkout_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.CheckoutAsync("topic", new CheckoutOptions { CreateBranch = true, StartPoint = target }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task AddWorktree_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Worktrees.AddAsync("other", target));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task Rebase_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.RebaseAsync("main", new RebaseOptions { Onto = target }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task Blame_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.BlameAsync("file", new BlameOptions { RevisionSpec = target }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task Compare_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Diff.CompareAsync(target, "HEAD"));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task ComparePatch_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Diff.ComparePatchAsync("HEAD", target));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task QueryCommits_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Commits.QueryByAsync(new LogOptions { IncludeReachableFrom = target }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task QuerySummaries_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Commits.QuerySummariesAsync(new LogOptions { ExcludeReachableFrom = target }));

        [Fact]
        public Task Prune_RejectsBlankExpiration() =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Maintenance.PruneAsync(new PruneOptions { Expire = "" }));

        [Fact]
        public Task Gc_RejectsBlankPruneExpiration() =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Maintenance.GcAsync(new GcOptions { PruneExpire = " " }));

        [Theory]
        [InlineData(" ")]
        [InlineData(InvalidArgument)]
        public Task Merge_RejectsInvalidMessageBeforeInspectingHead(string message) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.MergeAsync("main", options: new MergeOptions { Message = message }));

        [Fact]
        public Task Stash_RejectsBlankMessage() =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Stashes.AddAsync(""));

        [Fact]
        public Task QueryCommits_RejectsBlankAuthorPattern() =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Commits.QueryByAsync(new LogOptions { AuthorPattern = " " }));

        [Fact]
        public Task Compare_RejectsBlankDiffFilter() =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Diff.CompareAsync(options: new DiffOptions { DiffFilter = "" }));

        [Fact]
        public Task Pull_RejectsEmbeddedNullInBranchName() =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Network.PullAsync("origin", InvalidArgument));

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
        public Task Fetch_RejectsEmptyRefspecs() =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Network.FetchAsync("origin", new FetchOptions { RefSpecs = Array.Empty<string>() }));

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

        [Fact]
        public Task Merge_RejectsUnknownFastForwardStrategy() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.MergeAsync("topic", options: new MergeOptions { FastForwardStrategy = (FastForwardStrategy)42 }));

        [Fact]
        public Task Pull_RejectsUnknownFastForwardStrategy() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.Network.PullAsync(options: new PullOptions { FastForwardStrategy = (FastForwardStrategy)42 }));

        [Fact]
        public Task Compare_RejectsUnknownRenameDetection() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.Diff.CompareAsync(options: new DiffOptions { RenameDetection = (RenameDetectionMode)42 }));

        [Fact]
        public Task ConfigSet_RejectsUnknownLevel() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.Config.SetAsync("user.name", "Alice", InvalidLevel));

        [Fact]
        public Task ConfigGet_RejectsUnknownLevel() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(repo => repo.Config.GetAsync("user.name", InvalidLevel));

        [Fact]
        public Task ConfigList_RejectsUnknownLevel() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(repo => repo.Config.ListAsync(InvalidLevel));

        [Fact]
        public Task ConfigUnset_RejectsUnknownLevel() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(repo => repo.Config.UnsetAsync("user.name", InvalidLevel));

        [Fact]
        public Task QueryCommits_RejectsNegativeCount() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.Commits.QueryByAsync(new LogOptions { MaxCount = -1 }));

        [Fact]
        public Task QuerySummaries_RejectsNegativeSkip() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.Commits.QuerySummariesAsync(new LogOptions { Skip = -1 }));

        [Fact]
        public Task ComparePatch_RejectsNegativeContext() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.Diff.ComparePatchAsync(options: new DiffOptions { ContextLines = -1 }));

        [Fact]
        public Task CherryPick_RejectsZeroMainlineParent() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.CherryPickAsync("HEAD", options: new CherryPickOptions { MainlineParentNumber = 0 }));

        [Fact]
        public Task Revert_RejectsNegativeMainlineParent() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.RevertAsync("HEAD", options: new RevertOptions { MainlineParentNumber = -1 }));

        [Fact]
        public Task Blame_RejectsZeroStartLine() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.BlameAsync("file", new BlameOptions { StartLine = 0 }));

        [Fact]
        public Task Blame_RejectsEndBeforeStart() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.BlameAsync("file", new BlameOptions { StartLine = 3, EndLine = 2 }));

        [Fact]
        public Task RemoveStash_RejectsNegativeIndex() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(repo => repo.Stashes.RemoveAsync(-1));

        [Fact]
        public Task StreamCommits_RejectsNegativeCountOnFirstRead() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(async repo =>
            {
                await using var log = repo.Commits.StreamAsync(new LogOptions { MaxCount = -1 }).GetAsyncEnumerator();
                await log.MoveNextAsync();
            });

        private static async Task AssertRejectedAsync<TException>(Func<GitRepository, Task> execute)
            where TException : ArgumentException
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAsync<TException>(() => execute(repo));
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task Stage_TreatsLeadingDashAsALiteralPath()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            await recorder.CreateRepository(temp.Path).StageAsync("-literal");

            Assert.Equal(new[] { "--literal-pathspecs", "add", "--", "-literal" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task StageByPathSpec_PreservesGlob()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            await recorder.CreateRepository(temp.Path).StageByPathSpecAsync("*.txt");

            Assert.Equal(new[] { "add", "--", "*.txt" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task QueryCommits_AcceptsZeroCountAndSkip()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            await recorder.CreateRepository(temp.Path).Commits.QueryByAsync(new LogOptions { MaxCount = 0, Skip = 0 });

            var log = recorder.SingleRequest("log").Arguments;
            Assert.Contains("--max-count=0", log);
            Assert.Contains("--skip=0", log);
        }

        [Fact]
        public async Task ComparePatch_AcceptsZeroContext()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            await recorder.CreateRepository(temp.Path).Diff.ComparePatchAsync(options: new DiffOptions { ContextLines = 0 });

            Assert.Contains("-U0", recorder.SingleRequest("diff").Arguments);
        }
    }
}
