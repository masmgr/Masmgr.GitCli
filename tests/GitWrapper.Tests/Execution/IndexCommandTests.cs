using System;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class IndexCommandTests
    {
        [Fact]
        public async Task Unstage_ConfirmsUnbornBranchBeforeRemovingFromIndex()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            recorder.Responses.Enqueue(new GitCommandResult(1, "", "", TimeSpan.Zero));
            recorder.Responses.Enqueue(new GitCommandResult(0, "refs/heads/main\n", "", TimeSpan.Zero));
            recorder.Responses.Enqueue(new GitCommandResult(1, "", "", TimeSpan.Zero));
            await recorder.CreateRepository(temp.Path).UnstageAsync("file");
            Assert.Collection(recorder.Requests,
                r => Assert.Equal(new[] { "rev-parse", "--verify", "--quiet", "HEAD^{commit}" }, r.Arguments),
                r => Assert.Equal(new[] { "symbolic-ref", "-q", "HEAD" }, r.Arguments),
                r => Assert.Equal(new[] { "show-ref", "--verify", "--quiet", "refs/heads/main" }, r.Arguments),
                r => Assert.Equal(new[] { "--literal-pathspecs", "rm", "--cached", "-r", "--", "file" }, r.Arguments));
        }

        [Fact]
        public async Task StageAndUnstage_PassMultipleLiteralPaths()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.StageAsync(new[] { "a.cs", "b.cs" });
            Assert.Equal(new[] { "--literal-pathspecs", "add", "--", "a.cs", "b.cs" }, Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.UnstageAsync(new[] { "a.cs", "b.cs" });
            Assert.Equal(2, recorder.Requests.Count);
            Assert.Equal(new[] { "--literal-pathspecs", "restore", "--staged", "--", "a.cs", "b.cs" }, recorder.Requests[1].Arguments);
        }

        [Fact]
        public async Task StageAndUnstage_ByPathSpecPreserveGlob()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            var repo = recorder.CreateRepository(temp.Path);

            repo.StageByPathSpec("*.cs", new StageOptions { UpdateOnly = true });
            Assert.Equal(new[] { "add", "--update", "--", "*.cs" }, recorder.Requests[0].Arguments);
            await repo.UnstageByPathSpecAsync("*.cs");
            Assert.Equal(new[] { "restore", "--staged", "--", "*.cs" }, recorder.Requests[2].Arguments);
            Assert.Throws<ArgumentException>(() => repo.StageByPathSpec(" "));
            Assert.Equal(3, recorder.Requests.Count);
        }
    }
}
