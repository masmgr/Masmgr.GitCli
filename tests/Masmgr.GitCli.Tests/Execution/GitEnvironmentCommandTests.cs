using System;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class GitEnvironmentCommandTests
    {
        [Theory]
        [InlineData("git version 2.22.9", false)]
        [InlineData("git version 2.23.0.windows.1", true)]
        [InlineData("git version 3.0.0", true)]
        public async Task Environment_ProbesOnceWithoutRepositoryOrCredentials(string version, bool supported)
        {
            var recorder = new RecordingGitCommandExecutor(stdout: version);
            var options = new GitRepositoryOptions
            {
                CommandExecutor = recorder,
                DefaultCredentials = new UsernamePasswordCredentials("test", "unused")
            };
            var info = await GitEnvironment.GetInfoAsync(options);
            Assert.Null(info.ExecutablePath);
            Assert.Equal(supported, info.IsSupported);
            var request = Assert.Single(recorder.Requests);
            Assert.Equal(new[] { "--version" }, request.Arguments);
            Assert.Null(request.WorkingDirectory);
            Assert.Null(request.Credentials);
            Assert.True(GitEnvironment.IsAvailable(options));
        }

        [Fact]
        public async Task Environment_DistinguishesFailuresAndPropagatesCancellation()
        {
            var options = new GitRepositoryOptions { CommandExecutor = new RecordingGitCommandExecutor(stdout: "unknown") };
            Assert.False(await GitEnvironment.IsAvailableAsync(options));
            Assert.Throws<FormatException>(() => GitEnvironment.GetInfo(options));
            var failed = new RecordingGitCommandExecutor(exitCode: 42, stderr: "failed");
            options.CommandExecutor = failed;
            var error = await Assert.ThrowsAsync<Exceptions.GitException>(() => GitEnvironment.GetInfoAsync(options));
            Assert.Equal(42, error.ExitCode);
            Assert.False(GitEnvironment.IsAvailable(options));
            Assert.Equal(2, failed.TakeRequests().Count);

            var token = new CancellationToken(true);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GitEnvironment.IsAvailableAsync(options, token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GitEnvironment.GetInfoAsync(options, token));
            Assert.Empty(failed.Requests);
        }
    }
}
