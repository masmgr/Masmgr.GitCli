using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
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

        private static string CommitRecord(string id) =>
            string.Join("\0", id, "", "A", "a@b", "2026-01-01T10:20:30Z", "C", "c@d", "2026-01-01T10:20:30Z", "title", "title\n", "");

        [Theory]
        [InlineData(40, false)]
        [InlineData(64, false)]
        [InlineData(40, true)]
        [InlineData(64, true)]
        public async Task GetHeadCommit_LooksUpTheExactCommitById(int width, bool annotated)
        {
            using var temp = new Integration.TempDirectory();
            var id = new string('a', width);
            var output = annotated ? new string('b', width) + "\n" + id + " HEAD^{}\n" : id + "\n";
            var recorder = new RecordingGitCommandExecutor(stdout: CommitRecord(id));
            recorder.CommandResults["show-ref"] = new GitCommandResult(0, output, "", TimeSpan.Zero);

            var commit = await recorder.CreateRepository(temp.Path).GetHeadCommitAsync();

            Assert.Equal(id, commit!.Sha);
            Assert.Collection(recorder.Requests,
                r => Assert.Equal(new[] { "show-ref", "--verify", "--hash", "--dereference", "HEAD" }, r.Arguments),
                r => Assert.Equal(new[] { "log", "-1", "--no-show-signature", "--format=" + Masmgr.GitCli.Parsers.LogParser.WireFormat, "-z", id + "^{commit}", "--" }, r.Arguments));
        }

        [Theory]
        [InlineData("empty")]
        [InlineData("wrong")]
        [InlineData("invalid")]
        [InlineData("multiple")]
        [InlineData("invalid-extra")]
        public async Task SingleCommitQueries_RejectUnexpectedSuccessfulResponses(string response)
        {
            using var temp = new Integration.TempDirectory();
            var id = new string('a', 40);
            var wire = response switch
            {
                "empty" => "",
                "wrong" => CommitRecord(new string('b', 40)),
                "invalid" => CommitRecord("invalid"),
                "multiple" => CommitRecord(id) + CommitRecord(id),
                "invalid-extra" => CommitRecord(id) + CommitRecord("invalid"),
                _ => throw new ArgumentOutOfRangeException(nameof(response))
            };
            var recorder = new RecordingGitCommandExecutor(stdout: id + "\n");
            recorder.CommandResults["log"] = new GitCommandResult(0, wire, "", TimeSpan.Zero);
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Commits.LookupAsync("main"));
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.GetHeadCommitAsync());
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.CommitAsync("message"));
        }

        [Fact]
        public async Task SingleCommitQueries_ClassifyGitFailuresBeforeParsingOutput()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            recorder.CommandResults["log"] = new GitCommandResult(128, "partial", "fatal: missing commit", TimeSpan.Zero);
            var repo = recorder.CreateRepository(temp.Path);

            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.Commits.LookupAsync("main"));
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.GetHeadCommitAsync());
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
