using System;
using System.Threading.Tasks;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class BranchCommandTests
    {
        [Fact]
        public async Task TagQueries_UseNullTerminatedFields()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            await repo.Tags.ListAsync();
            await repo.Tags.GetAsync("v1");
            const string format = "--format=%(refname)%00%(refname:short)%00%(objecttype)%00%(objectname)%00%(*objectname)%00%(taggername)%00%(taggeremail)%00%(taggerdate:iso-strict)%00%(contents)%00";
            Assert.Equal(new[] { "for-each-ref", format, "refs/tags" }, recorder.Requests[0].Arguments);
            Assert.Equal(new[] { "for-each-ref", format, "refs/tags/v1" }, recorder.Requests[1].Arguments);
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
            Assert.Equal(new[] { "checkout", "--force", remote.CanonicalName, "--" }, recorder.Requests[0].Arguments);
            Assert.Throws<ArgumentException>(() => repo.Checkout(id, new CheckoutOptions { CreateBranch = true }));
            Assert.Single(recorder.Requests);
        }
    }
}
