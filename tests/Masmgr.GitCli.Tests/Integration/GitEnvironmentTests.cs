using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class GitEnvironmentTests
    {
        [Fact]
        public async Task Probe_UsesConfiguredGitAndMatchesRepositoryVersion()
        {
            using var temp = new TempDirectory();
            var detected = GitEnvironment.GetInfo();
            Assert.True(File.Exists(detected.ExecutablePath));
            Assert.True(detected.IsSupported);
            GitCommandTrace? trace = null;
            var options = new GitRepositoryOptions
            {
                GitExecutablePath = detected.ExecutablePath,
                CommandTracer = command => trace = command
            };
            var info = await GitEnvironment.GetInfoAsync(options);
            Assert.NotNull(trace);
            Assert.True(trace.IsSuccess);
            Assert.Null(trace.WorkingDirectory);
            Assert.Equal(detected.ExecutablePath, info.ExecutablePath);
            Assert.True(await GitEnvironment.IsAvailableAsync(options));
            var repo = await GitRepository.InitAsync(temp.Path, repositoryOptions: options);
            Assert.Equal(info.Version, await repo.Maintenance.GetGitVersionAsync());
            Assert.Equal(temp.Path, trace!.WorkingDirectory);
        }

        [Fact]
        public async Task Probe_DoesNotFallBackForMissingExplicitGit()
        {
            using var temp = new TempDirectory();
            var options = new GitRepositoryOptions { GitExecutablePath = Path.Combine(temp.Path, "missing-git") };
            Assert.False(GitEnvironment.IsAvailable(options));
            await Assert.ThrowsAsync<GitNotFoundException>(() => GitEnvironment.GetInfoAsync(options));
        }
    }
}
