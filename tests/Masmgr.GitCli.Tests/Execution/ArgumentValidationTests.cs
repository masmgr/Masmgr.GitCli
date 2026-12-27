using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;
using static Masmgr.GitCli.Tests.Execution.CommandValidation;

namespace Masmgr.GitCli.Tests.Execution
{
    public class ArgumentValidationTests
    {
        private const ConfigurationLevel InvalidLevel = (ConfigurationLevel)42;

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
        public Task Merge_RejectsUnknownFastForwardStrategy() =>
            AssertRejectedAsync<ArgumentOutOfRangeException>(
                repo => repo.MergeAsync("topic", options: new MergeOptions { FastForwardStrategy = (FastForwardStrategy)42 }));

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
    }
}
