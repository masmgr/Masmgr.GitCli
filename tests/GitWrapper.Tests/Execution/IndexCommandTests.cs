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
            recorder.CommandResults["rev-parse"] = new GitCommandResult(1, "", "", TimeSpan.Zero);
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(0, "refs/heads/main\n", "", TimeSpan.Zero);
            recorder.CommandResults["show-ref"] = new GitCommandResult(1, "", "", TimeSpan.Zero);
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
            Assert.Equal(new[] { "--literal-pathspecs", "restore", "--staged", "--", "a.cs", "b.cs" }, recorder.SingleRequest("restore").Arguments);
        }

        [Fact]
        public async Task StageAndUnstage_ByPathSpecPreserveGlob()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            var repo = recorder.CreateRepository(temp.Path);

            repo.StageByPathSpec("*.cs", new StageOptions { UpdateOnly = true });
            Assert.Equal(new[] { "add", "--update", "--", "*.cs" }, recorder.SingleRequest("add").Arguments);
            await repo.UnstageByPathSpecAsync("*.cs");
            Assert.Equal(new[] { "restore", "--staged", "--", "*.cs" }, recorder.SingleRequest("restore").Arguments);
            recorder.Requests.Clear();
            Assert.Throws<ArgumentException>(() => repo.StageByPathSpec(" "));
            Assert.Empty(recorder.Requests);
        }
    }
}
