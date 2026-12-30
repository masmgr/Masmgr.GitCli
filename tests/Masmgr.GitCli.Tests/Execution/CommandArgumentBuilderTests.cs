using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class CommandArgumentBuilderTests
    {
        [Theory]
        [InlineData(1, "fatal: unable to read HEAD")]
        [InlineData(128, "fatal: not a git repository")]
        public async Task HeadProbeFailure_StopsBeforeAnyMutation(int exitCode, string stderr)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(exitCode, stderr: stderr);
            var repo = recorder.CreateRepository(temp.Path);
            var error = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.UnstageAsync("file"));
            Assert.Equal(stderr, error.StandardError);
            Assert.Single(recorder.TakeRequests());
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.MergeAsync("topic"));
            Assert.Single(recorder.TakeRequests());
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Branches.AddAsync("topic", allowOverwrite: true));
            Assert.Single(recorder.TakeRequests());
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Tags.AddAsync("light"));
            Assert.Single(recorder.TakeRequests());
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Tags.AddAnnotatedAsync("release", "message"));
            Assert.Single(recorder.Requests);
        }

        [Fact]
        public async Task HistoryCommands_ScopeSignaturesAndCredentialsToTheMutation()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            var credentials = new UsernamePasswordCredentials("alice", "secret");
            var repo = recorder.CreateRepository(temp.Path, credentials);
            var identity = new Signature("Alice", "alice@example.org", DateTimeOffset.UtcNow);

            await repo.CherryPickAsync("feature", identity);
            await repo.RevertAsync("feature", identity);
            await repo.MergeAsync("feature", identity);
            await repo.Network.PullAsync(merger: identity);
            await repo.RebaseAsync("feature");

            foreach (var request in recorder.Requests)
            {
                var command = request.CommandName();
                Assert.Same(command == "pull" ? credentials : null, request.Credentials);
                var env = request.EnvironmentVariables;
                if (command is "cherry-pick" or "revert" or "merge" or "pull")
                {
                    Assert.Equal(identity.Name, env!["GIT_COMMITTER_NAME"]);
                    Assert.Equal(command != "cherry-pick", env.ContainsKey("GIT_AUTHOR_NAME"));
                }
                else
                {
                    Assert.False(env!.ContainsKey("GIT_AUTHOR_NAME"));
                    Assert.False(env.ContainsKey("GIT_COMMITTER_NAME"));
                }
            }
        }

        [Fact]
        public async Task Credentials_AreLimitedToRemoteCommands()
        {
            var recorder = new RecordingGitCommandExecutor();
            recorder.CommandResults["show-ref"] = new GitCommandResult(0, new string('a', 40), "", TimeSpan.Zero);
            var creds = new UsernamePasswordCredentials("alice", "secret");
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path, creds);
            await repo.RetrieveStatusAsync();
            await repo.Objects.ReadFileBytesAsync("HEAD", "file");
            await repo.Objects.CopyFileToStreamAsync("HEAD", "file", Stream.Null);
            await foreach (var _ in repo.Commits.StreamAsync()) { }
            Assert.All(recorder.TakeRequests(), request => Assert.Null(request.Credentials));
            await repo.Network.FetchAsync();
            await repo.Network.PushAsync("origin", "--force");
            await repo.Network.ListReferencesAsync("origin");
            await repo.Submodules.UpdateAsync();
            Assert.All(recorder.Requests, request =>
            {
                Assert.Same(creds, request.Credentials);
                Assert.True(request.Target.HasValue);
                Assert.Equal(request.CommandName() == "submodule" ? null : "origin", request.Target.Value.Remote);
            });
            Assert.Equal(new[] { "push", "--", "origin", "--force" }, recorder.SingleRequest("push").Arguments);
            await Assert.ThrowsAsync<ArgumentException>(() => repo.CheckoutAsync("--force"));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Commits.LookupAsync("--all"));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Branches.AddAsync("-d"));
        }
    }
}
