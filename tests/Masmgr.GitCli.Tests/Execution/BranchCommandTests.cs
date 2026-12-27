using System;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class BranchCommandTests
    {
        [Fact]
        public async Task BranchQueries_RequestTheSymbolicTargetForListAndLookup()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            const string format = "--format=" + Masmgr.GitCli.Parsers.RefParser.BranchFormat + "%09%(symref)";

            await repo.Branches.ListAsync();
            Assert.Contains(format, Assert.Single(recorder.TakeRequests()).Arguments);
            await repo.Branches.GetAsync("origin/release/HEAD");
            Assert.Contains(format, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task TagQueries_UseNullTerminatedFields()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            const string format = "--format=%(refname)%00%(refname:short)%00%(objecttype)%00%(objectname)%00%(*objectname)%00%(taggername)%00%(taggeremail)%00%(taggerdate:iso-strict)%00%(contents)%00";
            await repo.Tags.ListAsync();
            Assert.Equal(new[] { "for-each-ref", format, "refs/tags" }, Assert.Single(recorder.TakeRequests()).Arguments);

            await repo.Tags.GetAsync("v1");
            Assert.Equal(new[] { "for-each-ref", format, "refs/tags/v1" }, Assert.Single(recorder.TakeRequests()).Arguments);
        }

        [Fact]
        public async Task SetUpstream_PassesBranchAndTrackingReference()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Branches.SetUpstreamAsync("main", "origin/main");
            Assert.Equal(new[] { "branch", "--set-upstream-to=origin/main", "main" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task Checkout_UsesCanonicalTargetAndRejectsAmbiguousInput()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            var id = new ObjectId(new string('a', 40));
            var remote = new Branch("origin/topic", "refs/remotes/origin/topic", id, true, false);
            await repo.CheckoutAsync(remote, new CheckoutOptions { Force = true });
            Assert.Equal(new[] { "checkout", "--force", remote.CanonicalName, "--" }, Assert.Single(recorder.Requests).Arguments);
            Assert.Throws<ArgumentException>(() => repo.Checkout(id, new CheckoutOptions { CreateBranch = true }));
            Assert.Single(recorder.Requests);
        }
    }
}
