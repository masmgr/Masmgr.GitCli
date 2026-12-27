using System;
using System.IO;
using System.Threading.Tasks;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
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
    }
}
