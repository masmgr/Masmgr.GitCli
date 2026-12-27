using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;
using static Masmgr.GitCli.Tests.Execution.CommandValidation;

namespace Masmgr.GitCli.Tests.Execution
{
    public class RepositorySetupValidationTests
    {
        [Fact]
        public async Task InvalidReadLimit_PreventsInitAndCloneBeforeDirectoryCreation()
        {
            using var temp = new Integration.TempDirectory();
            var destination = Path.Combine(temp.Path, "unused");
            var recorder = new RecordingGitCommandExecutor();
            var options = new GitRepositoryOptions { MaxConcurrentReads = 0, CommandExecutor = recorder };

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>("maxConcurrentReads", () =>
                GitRepository.InitAsync(destination, repositoryOptions: options));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>("maxConcurrentReads", () =>
                GitRepository.CloneAsync("source", destination, repositoryOptions: options));

            Assert.False(Directory.Exists(destination));
            Assert.Empty(recorder.Requests);
        }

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
    }
}
