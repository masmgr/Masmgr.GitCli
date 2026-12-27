using System;
using System.IO;
using System.Threading.Tasks;
using GitWrapper.Execution;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class HeadResolutionTests
    {
        [Theory]
        [InlineData(0, "refs/heads/main\n", false)]
        [InlineData(1, "", true)]
        public async Task GetInfo_ConfirmsAmbiguousHeadWithSymbolicRef(int exitCode, string output, bool detached)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: ".\ntrue\n", stderr: "error: refname 'HEAD' is ambiguous\r\n");
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(exitCode, output, "", TimeSpan.Zero);

            var info = await recorder.CreateRepository(temp.Path).GetInfoAsync();

            Assert.Equal(detached, info.IsHeadDetached);
            Assert.False(info.IsHeadUnborn);
            Assert.Collection(recorder.Requests,
                r => Assert.Equal("rev-parse", r.CommandName()),
                r => Assert.Equal(new[] { "symbolic-ref", "-q", "HEAD" }, r.Arguments));
        }

        [Fact]
        public async Task GetInfo_PropagatesFailureOfAmbiguousHeadCheck()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: ".git\nfalse\n", stderr: "error: refname 'HEAD' is ambiguous\n");
            const string failure = "fatal: cannot read HEAD";
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(128, "", failure, TimeSpan.Zero);

            var error = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => recorder.CreateRepository(temp.Path).GetInfoAsync());

            Assert.Equal(failure, error.StandardError);
            Assert.Equal(2, recorder.Requests.Count);
        }

        [Theory]
        [InlineData("error: refname 'other' is ambiguous\n")]
        [InlineData("error: refname 'HEAD' is ambiguous\nerror: unrelated failure\n")]
        public async Task GetInfo_RejectsMissingHeadWithUnrelatedDiagnostics(string diagnostic)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: ".git\nfalse\n", stderr: diagnostic);
            await Assert.ThrowsAsync<InvalidDataException>(() => recorder.CreateRepository(temp.Path).GetInfoAsync());
            Assert.Single(recorder.Requests);
        }

        [Fact]
        public async Task GetInfo_ConfirmsUnbornBranchWhenGitResolvesHeadToATag()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: ".\ntrue\nrefs/tags/HEAD\n");
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(0, "refs/heads/empty\n", "", TimeSpan.Zero);
            recorder.CommandResults["show-ref"] = new GitCommandResult(1, "", "", TimeSpan.Zero);

            var info = await recorder.CreateRepository(temp.Path).GetInfoAsync();

            Assert.True(info.IsHeadUnborn);
            Assert.False(info.IsHeadDetached);
            Assert.Collection(recorder.Requests,
                r => Assert.Equal("rev-parse", r.CommandName()),
                r => Assert.Equal(new[] { "symbolic-ref", "-q", "HEAD" }, r.Arguments),
                r => Assert.Equal(new[] { "show-ref", "--verify", "--quiet", "refs/heads/empty" }, r.Arguments));
        }
    }
}
