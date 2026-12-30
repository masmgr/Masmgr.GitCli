using System;
using System.IO;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public sealed class SyncWrapperTests : IDisposable
    {
        private static readonly string Id = new string('a', 40);
        private static readonly string[] ResolveHead = { "show-ref", "--verify", "--hash", "HEAD" };

        private readonly Integration.TempDirectory _temp = new();
        private readonly RecordingGitCommandExecutor _recorder = new();
        private readonly GitRepository _repo;

        public SyncWrapperTests()
        {
            _recorder.CommandResults["rev-parse"] = new GitCommandResult(0, Id, "", TimeSpan.Zero);
            _recorder.CommandResults["show-ref"] = _recorder.CommandResults["rev-parse"];
            _repo = _recorder.CreateRepository(_temp.Path);
        }

        public void Dispose() => _temp.Dispose();

        private GitCommandRequest AssertCommand(Action invoke, params string[] expected)
        {
            invoke();
            var request = Assert.Single(_recorder.TakeRequests());
            Assert.Equal(expected, request.Arguments);
            return request;
        }

        private void AssertSequence(Action invoke, params string[][] expected)
        {
            invoke();
            var requests = _recorder.TakeRequests();
            Assert.Equal(expected.Length, requests.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(expected[i], requests[i].Arguments);
            }
        }

        [Fact]
        public void Index_UsesLiteralPathsAndChecksHeadBeforeUnstaging()
        {
            AssertCommand(() => _repo.StageAll(), "add", "--all");
            AssertCommand(() => _repo.Stage(new[] { "a.txt" }), "--literal-pathspecs", "add", "--", "a.txt");
            var restore = new[] { "--literal-pathspecs", "restore", "--staged", "--source=" + Id + "^{commit}", "--", "a.txt" };
            AssertSequence(() => _repo.Unstage("a.txt"), ResolveHead, restore);
            AssertSequence(() => _repo.Unstage(new[] { "a.txt" }), ResolveHead, restore);
            AssertCommand(() => _repo.Index.Remove(new[] { "a.txt" }), "--literal-pathspecs", "rm", "--", "a.txt");
            AssertCommand(() => _repo.Index.Move("a.txt", "b.txt"), "mv", "--", "a.txt", "b.txt");
        }

        [Fact]
        public void Worktree_ForwardsRevisionPathsAndResetMode()
        {
            AssertCommand(() => _repo.Checkout("main"), "checkout", "main", "--");
            AssertCommand(() => _repo.CheckoutPaths("HEAD", new[] { "a.txt" }), "--literal-pathspecs", "checkout", "HEAD", "--", "a.txt");
            AssertCommand(() => _repo.Reset(ResetMode.Soft, "HEAD"), "reset", "--soft", "HEAD", "--");
            AssertCommand(() => _repo.Reset(ResetMode.Mixed, "topic"), "reset", "--mixed", "topic", "--");
            AssertCommand(() => _repo.Reset(ResetMode.Hard, "HEAD~"), "reset", "--hard", "HEAD~", "--");
            AssertCommand(() => _repo.Reset(ResetMode.Mixed, null), "reset", "--mixed");
            AssertCommand(() => _repo.ExecuteRaw(new[] { "status" }), "status");
            AssertCommand(() => _repo.Blame("a.txt"), "blame", "--line-porcelain", "--no-textconv", "--", "a.txt");
        }

        [Fact]
        public void MergeAndPull_CheckAncestryAgainstTheCorrectTarget()
        {
            var checkIndex = new[] { "ls-files", "--unmerged", "-z" };
            var checkConflicts = new[] { "diff", "--name-only", "--diff-filter=U", "-z" };
            var ancestry = new[] { "merge-base", "--is-ancestor", Id, Id };
            AssertSequence(() => _repo.Merge("feature"), ResolveHead,
                new[] { "rev-parse", "--verify", "--quiet", "feature^{commit}" },
                checkIndex, new[] { "merge", "feature" }, checkConflicts, ResolveHead, ancestry);
            AssertSequence(() => _repo.Network.Pull(), ResolveHead, checkIndex, new[] { "pull", "--no-rebase" }, checkConflicts, ResolveHead,
                new[] { "rev-parse", "--verify", "--quiet", "FETCH_HEAD^{commit}" }, ancestry);
        }

        [Fact]
        public void Sequencers_AbortAndContinueTheRequestedOperation()
        {
            AssertCommand(() => _repo.AbortMerge(), "merge", "--abort");
            AssertCommand(() => _repo.AbortCherryPick(), "cherry-pick", "--abort");
            AssertCommand(() => _repo.ContinueCherryPick(), "cherry-pick", "--continue");
            AssertCommand(() => _repo.AbortRevert(), "revert", "--abort");
            AssertCommand(() => _repo.ContinueRevert(), "revert", "--continue");
            AssertCommand(() => _repo.AbortRebase(), "rebase", "--abort");
            AssertCommand(() => _repo.ContinueRebase(), "rebase", "--continue");
        }

        [Fact]
        public void BranchesAndTags_UseQualifiedReferences()
        {
            const string branchFormat = "--format=" + RefParser.BranchWireFormat;
            const string tagFormat = "--format=" + RefParser.TagWireFormat;
            AssertCommand(() => _repo.Branches.List(), "for-each-ref", branchFormat, "refs/heads", "refs/remotes");
            AssertCommand(() => _repo.Branches.Get("main"), "for-each-ref", branchFormat, "refs/heads/main", "refs/remotes/main");
            AssertCommand(() => _repo.Branches.Remove("old"), "branch", "-d", "old");
            AssertCommand(() => _repo.Branches.SetUpstream("main", "origin/main"), "branch", "--set-upstream-to=origin/main", "main");
            AssertCommand(() => _repo.Tags.List(), "for-each-ref", tagFormat, "refs/tags");
            AssertCommand(() => _repo.Tags.Get("v1.0"), "for-each-ref", tagFormat, "refs/tags/v1.0");
            AssertCommand(() => _repo.Tags.Remove("v1.0"), "tag", "-d", "v1.0");
        }

        [Fact]
        public void Commits_UseTheWireFormatAndRejectInvalidIds()
        {
            AssertSequence(() => _repo.Commits.QueryBy(), ResolveHead,
                new[] { "log", "--no-show-signature", "--format=" + LogParser.WireFormat, "-z", Id + "^{commit}", "--" });
            _recorder.CommandResults["rev-parse"] = new GitCommandResult(0, "invalid", "", TimeSpan.Zero);
            var revision = new[] { "rev-parse", "--verify", "--quiet", "HEAD^{commit}" };
            AssertCommand(() => Assert.Throws<InvalidDataException>(() => _repo.Commits.Lookup("HEAD")), revision);
            AssertCommand(() => Assert.Throws<InvalidDataException>(() => _repo.Commits.ResolveId("HEAD")), revision);
        }

        [Fact]
        public void Config_ReadsEffectiveValuesAndUnsetsLocally()
        {
            AssertCommand(() => _repo.Config.Get("user.name"), "config", "--null", "--get", "user.name");
            AssertCommand(() => _repo.Config.List(), "config", "--list", "--null");
            AssertCommand(() => _repo.Config.Unset("user.name"), "config", "--local", "--unset", "user.name");
        }

        [Fact]
        public void Diff_RequestsTheExpectedOutputForEachView()
        {
            AssertSequence(() => _repo.Diff.Compare(),
                new[] { "diff", "--name-status", "-z", "--" }, new[] { "diff", "--numstat", "-z", "--" });
            AssertCommand(() => _repo.Diff.ComparePatch(), "diff", "--patch", "--no-ext-diff", "--no-textconv", "--src-prefix=a/", "--dst-prefix=b/", "--");
            AssertCommand(() => _repo.Diff.CompareFileChanges("v1", "v2"), "diff", "--name-status", "-z", "v1", "v2", "--");
            AssertCommand(() => _repo.Diff.CompareFileNames("v1", "v2"), "diff", "--name-only", "-z", "v1", "v2", "--");
        }

        [Fact]
        public void Network_SeparatesRemoteNamesAndUrlsFromFlags()
        {
            const string url = "https://example.com/u.git";
            AssertCommand(() => _repo.Network.Fetch(), "fetch", "--", "origin");
            AssertCommand(() => _repo.Network.Push(), "push", "--", "origin");
            AssertCommand(() => _repo.Network.ListReferences("origin"), "ls-remote", "--", "origin");
            AssertCommand(() => _repo.Remotes.List(), "remote", "-v");
            AssertCommand(() => _repo.Remotes.Get("origin"), "remote", "-v");
            AssertCommand(() => _repo.Remotes.Add("upstream", url), "remote", "add", "--", "upstream", url);
            AssertCommand(() => _repo.Remotes.UpdateUrl("upstream", url), "remote", "set-url", "--", "upstream", url);
            AssertCommand(() => _repo.Remotes.Remove("upstream"), "remote", "remove", "--", "upstream");
        }

        [Fact]
        public void Stashes_SelectTheNewestEntryByDefault()
        {
            var list = new[] { "stash", "list", "--format=" + StashParser.FormatString, "-z" };
            AssertCommand(() => _repo.Stashes.List(), list);
            AssertSequence(() => _repo.Stashes.Add("wip"), new[] { "stash", "push", "-m", "wip" }, list);
            AssertCommand(() => _repo.Stashes.Apply(), "stash", "apply", "stash@{0}");
            AssertCommand(() => _repo.Stashes.Pop(), "stash", "pop", "stash@{0}");
            AssertCommand(() => _repo.Stashes.Remove(), "stash", "drop", "stash@{0}");
            AssertCommand(() => _repo.Stashes.Clear(), "stash", "clear");
        }

        [Fact]
        public void Objects_DistinguishDirectAndBatchReads()
        {
            var read = new[] { "cat-file", "blob", "HEAD:a.txt" };
            AssertCommand(() => _repo.Objects.ReadFileBytes("HEAD", "a.txt"), read);
            AssertCommand(() => _repo.Objects.ReadFileText("HEAD", "a.txt"), read);
            AssertCommand(() => _repo.Objects.CopyFileToStream("HEAD", "a.txt", Stream.Null), read);
            var batch = AssertCommand(() => Assert.Throws<InvalidDataException>(() => _repo.Objects.ReadFilesBatch("HEAD", new[] { "a.txt" })),
                "cat-file", "--batch", "--buffer");
            Assert.Equal("HEAD:a.txt\n", batch.StandardInput);
            AssertCommand(() => _repo.Objects.ListTree("HEAD"), "ls-tree", "-r", "--name-only", "-z", "HEAD");
        }

        [Fact]
        public void Maintenance_UsesDefaultFlags()
        {
            AssertCommand(() => _repo.Maintenance.CountObjects(), "count-objects", "-v");
            AssertCommand(() => _repo.Maintenance.Gc(), "gc");
            AssertCommand(() => _repo.Maintenance.Prune(), "prune");
            AssertCommand(() => _repo.Maintenance.Repack(), "repack", "-a", "-d");
            AssertCommand(() => _repo.Maintenance.Fsck(), "fsck");
            AssertCommand(() => _repo.Maintenance.WriteCommitGraph(), "commit-graph", "write", "--reachable", "--changed-paths");
            AssertCommand(() => _repo.Maintenance.Clean(), "clean", "-f");
        }

        [Fact]
        public void SubmodulesAndWorktrees_UseDefaultFlags()
        {
            AssertCommand(() => _repo.Submodules.List(), "submodule", "status");
            AssertCommand(() => _repo.Submodules.Update(), "submodule", "update", "--init");
            AssertCommand(() => _repo.Submodules.Sync(), "submodule", "sync");
            AssertCommand(() => _repo.Worktrees.List(), "worktree", "list", "--porcelain");
            AssertCommand(() => _repo.Worktrees.Prune(), "worktree", "prune");
        }
    }
}
