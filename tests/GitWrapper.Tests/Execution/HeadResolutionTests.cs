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

            var info = await recorder.CreateRepository(temp.Path, bare: true).GetInfoAsync();

            Assert.DoesNotContain("--show-toplevel", recorder.SingleRequest("rev-parse").Arguments);
            Assert.Equal(detached, info.IsHeadDetached);
            Assert.False(info.IsHeadUnborn);
            Assert.Equal(new[] { "symbolic-ref", "-q", "HEAD" }, recorder.SingleRequest("symbolic-ref").Arguments);
            if (!detached)
            {
                Assert.Equal(new[] { "show-ref", "--verify", "--quiet", "refs/heads/main" }, recorder.SingleRequest("show-ref").Arguments);
            }
            Assert.Equal(detached ? 2 : 3, recorder.Requests.Count);
        }

        [Theory]
        [InlineData("fatal: 'HEAD' - not a valid ref\nfatal: unrelated failure\n")]
        [InlineData("fatal: 'main' - not a valid ref\n")]
        public async Task GetHeadCommit_PropagatesUnexpectedRefErrors(string error)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(128, stderr: error);
            var failure = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => recorder.CreateRepository(temp.Path).GetHeadCommitAsync());
            Assert.Equal(error, failure.StandardError);
            Assert.Single(recorder.Requests);
        }

        [Fact]
        public async Task GetHeadCommit_LooksUpTheExactTipById()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var id = new string('a', 40);
            recorder.CommandResults["show-ref"] = new GitCommandResult(0, id + "\n", "", TimeSpan.Zero);

            await recorder.CreateRepository(temp.Path).GetHeadCommitAsync();

            Assert.Collection(recorder.Requests,
                r => Assert.Equal(new[] { "show-ref", "--verify", "--hash", "HEAD" }, r.Arguments),
                r => Assert.Contains(id + "^{commit}", r.Arguments));
        }

        [Fact]
        public async Task GetInfo_PropagatesFailureOfAmbiguousHeadCheck()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: ".\ntrue\n", stderr: "error: refname 'HEAD' is ambiguous\n");
            const string failure = "fatal: cannot read HEAD";
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(128, "", failure, TimeSpan.Zero);

            var error = await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => recorder.CreateRepository(temp.Path, bare: true).GetInfoAsync());

            Assert.Equal(failure, error.StandardError);
            Assert.Equal(2, recorder.Requests.Count);
        }

        [Theory]
        [InlineData("error: refname 'other' is ambiguous\n")]
        [InlineData("error: refname 'HEAD' is ambiguous\nerror: unrelated failure\n")]
        public async Task GetInfo_RejectsMissingHeadWithUnrelatedDiagnostics(string diagnostic)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: ".\ntrue\n", stderr: diagnostic);
            await Assert.ThrowsAsync<InvalidDataException>(() => recorder.CreateRepository(temp.Path, bare: true).GetInfoAsync());
            Assert.Single(recorder.Requests);
        }

        [Theory]
        [InlineData("refs/heads/other\n", "")]
        [InlineData("refs/tags/HEAD\n", "")]
        [InlineData("refs/heads/HEAD\n", "")]
        [InlineData("", "error: refname 'HEAD' is ambiguous\n")]
        public async Task GetInfo_VerifiesTheSymbolicTargetWhenOtherRefsAreNamedHead(string name, string diagnostic)
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: ".\ntrue\n" + name, stderr: diagnostic);
            recorder.CommandResults["symbolic-ref"] = new GitCommandResult(0, "refs/heads/empty\n", "", TimeSpan.Zero);
            recorder.CommandResults["show-ref"] = new GitCommandResult(1, "", "", TimeSpan.Zero);

            var info = await recorder.CreateRepository(temp.Path, bare: true).GetInfoAsync();

            Assert.True(info.IsHeadUnborn);
            Assert.False(info.IsHeadDetached);
            Assert.Collection(recorder.Requests,
                r => Assert.Equal("rev-parse", r.CommandName()),
                r => Assert.Equal(new[] { "symbolic-ref", "-q", "HEAD" }, r.Arguments),
                r => Assert.Equal(new[] { "show-ref", "--verify", "--quiet", "refs/heads/empty" }, r.Arguments));
        }
    }
}
