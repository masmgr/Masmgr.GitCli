using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Credentials;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class CommandArgumentBuilderTests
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
        public async Task RawEmptyArguments_AreRejectedBeforeExecution()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            await Assert.ThrowsAsync<ArgumentException>(() => repo.ExecuteRawAsync(Array.Empty<string>()));
            Assert.Empty(recorder.Requests);
        }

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
            Assert.Single(recorder.Requests);
            recorder.Requests.Clear();
            await Assert.ThrowsAnyAsync<Exceptions.GitException>(() => repo.MergeAsync("topic"));
            Assert.Single(recorder.Requests);
        }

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
        public async Task MergeAsync_ChecksAncestryWhenHeadIsUnchanged()
        {
            var id = new string('a', 40);
            var recorder = new RecordingGitCommandExecutor(stdout: id);
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);
            await repo.MergeAsync("feature");
            Assert.Equal(new[] { "rev-parse", "--verify", "--quiet", "feature^{commit}" }, recorder.Requests[1].Arguments);
            Assert.Equal(new[] { "merge-base", "--is-ancestor", id, id }, recorder.Requests[4].Arguments);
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
                var command = request.Arguments[0];
                Assert.Same(command == "pull" ? credentials : null, request.Credentials);
                var env = request.EnvironmentVariables;
                if (command is "cherry-pick" or "revert" or "merge" or "pull")
                {
                    Assert.Equal(identity.Name, env!["GIT_COMMITTER_NAME"]);
                    Assert.Equal(command != "cherry-pick", env.ContainsKey("GIT_AUTHOR_NAME"));
                }
                else
                {
                    Assert.Null(env);
                }
            }
        }

        [Fact]
        public async Task Credentials_AreLimitedToRemoteCommands()
        {
            var recorder = new RecordingGitCommandExecutor();
            var creds = new UsernamePasswordCredentials("alice", "secret");
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path, creds);
            await repo.RetrieveStatusAsync();
            await repo.Objects.ReadFileBytesAsync("HEAD", "file");
            await repo.Objects.CopyFileToStreamAsync("HEAD", "file", Stream.Null);
            await foreach (var _ in repo.Commits.StreamAsync()) { }
            Assert.All(recorder.Requests, request => Assert.Null(request.Credentials));
            recorder.Requests.Clear();
            await repo.Network.FetchAsync();
            await repo.Network.PushAsync("origin", "--force");
            await repo.Network.ListReferencesAsync("origin");
            await repo.Submodules.UpdateAsync();
            Assert.All(recorder.Requests, request => Assert.Same(creds, request.Credentials));
            Assert.Equal(new[] { "push", "--", "origin", "--force" }, recorder.Requests[1].Arguments);
            await Assert.ThrowsAsync<ArgumentException>(() => repo.CheckoutAsync("--force"));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Commits.LookupAsync("--all"));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Branches.AddAsync("-d"));
        }

        [Fact]
        public async Task CloneAsync_BuildsExpectedArgumentsAndPassesCredentials()
        {
            var recorder = new RecordingGitCommandExecutor();
            var creds = new UsernamePasswordCredentials("alice", "secret");
            var repoOpts = new GitRepositoryOptions { CommandExecutor = recorder };

            using var temp = new Integration.TempDirectory();
            var repo = await GitRepository.CloneAsync(
                "https://example.com/org/repo.git",
                temp.Path,
                new CloneOptions
                {
                    IsBare = true,
                    BranchName = "develop",
                    RecurseSubmodules = true,
                    Depth = 1,
                    SingleBranch = true,
                    Credentials = creds
                },
                repoOpts);

            Assert.NotNull(repo);
            var req = Assert.Single(recorder.Requests);
            Assert.Equal(
                new[]
                {
                    "clone", "--bare", "--branch", "develop",
                    "--recurse-submodules", "--depth=1", "--single-branch",
                    "--", "https://example.com/org/repo.git", temp.Path
                },
                req.Arguments);
            Assert.Same(creds, req.Credentials);
        }

        [Fact]
        public async Task FetchAsync_BuildsAllOptionFlags()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Network.FetchAsync(
                "upstream",
                new FetchOptions
                {
                    Prune = true,
                    FetchTags = true,
                    Depth = 5,
                    RefSpecs = new[] { "refs/heads/main:refs/remotes/upstream/main" }
                });

            var req = Assert.Single(recorder.Requests);
            Assert.Equal(
                new[] { "fetch", "--prune", "--tags", "--depth=5", "--", "upstream", "refs/heads/main:refs/remotes/upstream/main" },
                req.Arguments);

            recorder.Requests.Clear();
            await repo.Network.FetchAsync(null, new FetchOptions { AllRemotes = true });
            Assert.Equal(new[] { "fetch", "--all" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task PullAsync_DoesNotTreatRemoteNameAsRebaseFlag()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var previous = new string('a', 40);
            var merged = new string('b', 40);
            var fetched = new string('c', 40);
            foreach (var output in new[] { previous, "", merged, fetched, "" })
            {
                recorder.Responses.Enqueue(new GitCommandResult(0, output, "", TimeSpan.Zero));
            }

            var result = await recorder.CreateRepository(temp.Path).Network.PullAsync("--rebase", "main");
            Assert.Equal(MergeStatus.NonFastForward, result.Status);
            Assert.Equal(new[] { "pull", "--", "--rebase", "main" }, recorder.Requests[1].Arguments);
            Assert.Equal(new[] { "merge-base", "--is-ancestor", previous, merged }, recorder.Requests[4].Arguments);
        }

        [Fact]
        public async Task PullAsync_BuildsRebasePruneAndFastForwardFlags()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Network.PullAsync(
                "origin",
                "main",
                options: new PullOptions
                {
                    Rebase = true,
                    Prune = true
                });

            Assert.True(recorder.Requests.Count >= 2);
            Assert.Equal(
                new[] { "pull", "--rebase", "--prune", "--", "origin", "main" },
                recorder.Requests[1].Arguments);
            recorder.Requests.Clear();
            await repo.Network.PullAsync(options: new PullOptions { FastForwardStrategy = FastForwardStrategy.FastForwardOnly });
            Assert.Equal(new[] { "pull", "--ff-only" }, recorder.Requests[1].Arguments);
        }

        [Fact]
        public async Task PushAsync_BuildsForceWithLeaseSetUpstreamTagsAndDeleteFlags()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Network.PushAsync(
                "origin",
                "feature/x",
                new PushOptions
                {
                    ForceWithLease = true,
                    SetUpstream = true,
                    PushTags = true
                });

            Assert.Equal(
                new[] { "push", "--force-with-lease", "--set-upstream", "--tags", "--", "origin", "feature/x" },
                Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Network.PushAsync(
                "origin",
                "old-branch",
                new PushOptions { Force = true, Delete = true });

            Assert.Equal(
                new[] { "push", "--force", "--delete", "--", "origin", "old-branch" },
                Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task ExecuteRawAsync_ForwardsArgumentsAndThrowFlag()
        {
            var recorder = new RecordingGitCommandExecutor(exitCode: 42, stdout: "out", stderr: "err");
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            var result = await repo.ExecuteRawAsync(new[] { "version" }, throwOnNonZeroExitCode: false);

            Assert.Equal(42, result.ExitCode);
            Assert.Equal("out", result.StandardOutput);
            Assert.Equal("err", result.StandardError);
            var req = Assert.Single(recorder.Requests);
            Assert.False(req.ThrowOnNonZeroExitCode);
            Assert.Equal(new[] { "version" }, req.Arguments);
        }

        [Fact]
        public async Task CommitQueryByAsync_BuildsAllLogOptionFlagsAndRanges()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            var since = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var until = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);

            await repo.Commits.QueryByAsync(new LogOptions
            {
                FirstParentOnly = true,
                Since = since,
                Until = until,
                IncludeReachableFrom = "main"
            });

            var firstArgs = recorder.Requests[0].Arguments;
            Assert.Contains("--first-parent", firstArgs);
            Assert.Contains("--since=" + since.ToString("O"), firstArgs);
            Assert.Contains("--until=" + until.ToString("O"), firstArgs);
            Assert.Contains("main", firstArgs);

            recorder.Requests.Clear();
            await repo.Commits.QueryByAsync(new LogOptions { ExcludeReachableFrom = "v1.0.0" });
            var excludeArgs = Assert.Single(recorder.Requests).Arguments;
            Assert.Contains("^v1.0.0", excludeArgs);
            Assert.Contains("HEAD", excludeArgs);
        }

        [Fact]
        public async Task SetUpstreamStashClearAndMultiPathStageUnstage_BuildExpectedArguments()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Branches.SetUpstreamAsync("main", "origin/main");
            Assert.Equal(new[] { "branch", "--set-upstream-to=origin/main", "main" }, recorder.Requests[0].Arguments);

            recorder.Requests.Clear();
            await repo.Stashes.ClearAsync();
            Assert.Equal(new[] { "stash", "clear" }, Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.StageAsync(new[] { "a.cs", "b.cs" });
            Assert.Equal(new[] { "--literal-pathspecs", "add", "--", "a.cs", "b.cs" }, Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.UnstageAsync(new[] { "a.cs", "b.cs" });
            Assert.Equal(2, recorder.Requests.Count);
            Assert.Equal(new[] { "--literal-pathspecs", "restore", "--staged", "--", "a.cs", "b.cs" }, recorder.Requests[1].Arguments);
        }

        [Fact]
        public void SyncWrappers_WireThroughToUnderlyingCommands()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            repo.StageAll();
            repo.Stage(new[] { "a.txt" });
            repo.Unstage("a.txt");
            repo.Unstage(new[] { "a.txt" });
            repo.Checkout("main");
            repo.CheckoutPaths("HEAD", new[] { "a.txt" });
            repo.Merge("feature");
            repo.AbortMerge();
            repo.Reset(ResetMode.Soft, "HEAD");
            repo.ExecuteRaw(new[] { "status" });

            repo.Branches.List();
            repo.Branches.Get("main");
            repo.Branches.Remove("old");
            repo.Branches.SetUpstream("main", "origin/main");

            repo.Commits.QueryBy();
            recorder.Responses.Enqueue(new GitCommandResult(0, "invalid", "", TimeSpan.Zero));
            Assert.Throws<InvalidDataException>(() => repo.Commits.Lookup("HEAD"));

            repo.Config.Get("user.name");
            repo.Config.List();
            repo.Config.Unset("user.name");

            repo.Diff.Compare();
            repo.Diff.ComparePatch();

            repo.Index.Remove(new[] { "a.txt" });
            repo.Index.Move("a.txt", "b.txt");

            repo.Network.Fetch();
            repo.Network.Pull();
            repo.Network.Push();
            repo.Network.ListReferences("origin");

            repo.Remotes.List();
            repo.Remotes.Get("origin");
            repo.Remotes.Add("upstream", "https://example.com/u.git");
            repo.Remotes.UpdateUrl("upstream", "https://example.com/u2.git");
            repo.Remotes.Remove("upstream");

            repo.Stashes.List();
            repo.Stashes.Add("wip");
            repo.Stashes.Apply();
            repo.Stashes.Pop();
            repo.Stashes.Remove();
            repo.Stashes.Clear();

            repo.Tags.List();
            repo.Tags.Get("v1.0");
            repo.Tags.Remove("v1.0");

            recorder.Responses.Enqueue(new GitCommandResult(0, "invalid", "", TimeSpan.Zero));
            Assert.Throws<InvalidDataException>(() => repo.Commits.ResolveId("HEAD"));
            repo.Diff.CompareFileChanges("v1", "v2");
            repo.Diff.CompareFileNames("v1", "v2");
            repo.Objects.ReadFileBytes("HEAD", "a.txt");
            repo.Objects.ReadFileText("HEAD", "a.txt");
            Assert.Throws<InvalidDataException>(() => repo.Objects.ReadFilesBatch("HEAD", new[] { "a.txt" }));
            repo.Objects.CopyFileToStream("HEAD", "a.txt", Stream.Null);
            repo.Objects.ListTree("HEAD");
            repo.Maintenance.CountObjects();
            repo.Maintenance.Gc();
            repo.Maintenance.Prune();
            repo.Maintenance.Repack();
            repo.Maintenance.Fsck();
            repo.Maintenance.WriteCommitGraph();

            Assert.True(recorder.Requests.Count >= 50);
        }

        [Fact]
        public async Task DiffOptions_BuildsRenameDetectionDiffFilterAndMergeBaseFlags()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Diff.CompareFileNamesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Disabled,
                DiffFilter = "AM",
                UseMergeBase = true
            });

            var args1 = Assert.Single(recorder.Requests).Arguments;
            Assert.Contains("--no-renames", args1);
            Assert.Contains("--diff-filter=AM", args1);
            Assert.Contains("v1.0...v2.0", args1);

            recorder.Requests.Clear();
            await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Renames,
                RenameSimilarityThreshold = 75
            });
            Assert.Contains("-M75%", Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions
            {
                RenameDetection = RenameDetectionMode.Copies,
                RenameSimilarityThreshold = 60
            });
            Assert.Contains("-C60%", Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions { RenameDetection = RenameDetectionMode.Renames });
            Assert.Contains("-M", Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions { RenameDetection = RenameDetectionMode.Copies });
            Assert.Contains("-C", Assert.Single(recorder.Requests).Arguments);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions { RenameSimilarityThreshold = 0 }));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                repo.Diff.CompareFileChangesAsync("v1.0", "v2.0", new DiffOptions { RenameSimilarityThreshold = 101 }));
        }

        [Fact]
        public async Task LargePathBatch_UsesLiteralTreeQueryAndFallsBackForMissingEntries()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var paths = new List<string> { "--help", ":(glob)*", "folder\\file" };
            for (int i = 0; i < 300; i++)
            {
                paths.Add("file" + i);
            }
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadFilesBatchAsync("HEAD", paths));
            var expected = new List<string> { "--literal-pathspecs", "ls-tree", "--full-tree", "-z", "HEAD", "--" };
            paths[2] = "folder/file";
            expected.AddRange(paths);
            Assert.Equal(expected, recorder.Requests[0].Arguments);
            Assert.Equal(new[] { "cat-file", "--batch", "--buffer" }, recorder.Requests[1].Arguments);
        }

        [Fact]
        public async Task BufferedExecutor_PreservesBinaryPayloadAndMissingPaths()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var output = new List<byte>(System.Text.Encoding.ASCII.GetBytes(new string('a', 40) + " blob 4\r\n"));
            var contents = new byte[] { 0, 255, 13, 10 };
            output.AddRange(contents);
            output.AddRange(System.Text.Encoding.ASCII.GetBytes("\nHEAD:b missing\r\n"));
            recorder.BinaryOutput = output.ToArray();
            var repo = recorder.CreateRepository(temp.Path);

            var files = await repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "a", "b" });

            Assert.Equal(contents, files["a"]);
            Assert.Null(files["b"]);
            Assert.Equal("HEAD:a\nHEAD:b\n", Assert.Single(recorder.Requests).StandardInput);
        }

        [Fact]
        public async Task BufferedExecutor_ClassifiesGitFailureBeforeParsingBatch()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(128, stderr: "fatal: broken object store");
            var repo = recorder.CreateRepository(temp.Path);
            var failure = await Assert.ThrowsAsync<Exceptions.GitException>(() =>
                repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "a" }));
            Assert.Equal("fatal: broken object store", failure.StandardError);
            Assert.Single(recorder.Requests);
        }

        [Fact]
        public async Task ReadFilesBatchAsync_EmptyInput_SkipsProcessExecution()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            var result = await repo.Objects.ReadFilesBatchAsync("HEAD", Array.Empty<string>());

            Assert.Empty(result);
            Assert.Empty(recorder.Requests);
        }

        [Fact]
        public async Task MaintenanceFsckAsync_NonZeroExit_ReturnsUnhealthyResultWithFindings()
        {
            var recorder = new RecordingGitCommandExecutor(exitCode: 1, stdout: "", stderr: "missing blob abcdef\ndangling commit 123456\n");
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            var fsck = await repo.Maintenance.FsckAsync();

            Assert.False(fsck.IsHealthy);
            Assert.Equal(2, fsck.Findings.Count);
            Assert.Contains("missing blob abcdef", fsck.Findings);
        }

        [Fact]
        public async Task ExtendedCommands_SubmodulesWorktreesCleanArchiveAndSequencers_BuildExpectedArguments()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Submodules.ListAsync(recursive: true);
            Assert.Equal(new[] { "submodule", "status", "--recursive" }, recorder.Requests[0].Arguments);

            recorder.Requests.Clear();
            await repo.Submodules.UpdateAsync(new SubmoduleUpdateOptions { Init = true, Recursive = true, Remote = true });
            Assert.Equal(new[] { "submodule", "update", "--init", "--recursive", "--remote" }, Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Submodules.SyncAsync(recursive: true);
            Assert.Equal(new[] { "submodule", "sync", "--recursive" }, Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.CherryPickAsync("abc123", options: new CherryPickOptions { NoCommit = true, MainlineParentNumber = 1 });
            Assert.Equal(new[] { "cherry-pick", "--no-commit", "-m", "1", "abc123" }, recorder.Requests[1].Arguments);

            recorder.Requests.Clear();
            await repo.RevertAsync("abc123", options: new RevertOptions { NoCommit = true, MainlineParentNumber = 1 });
            Assert.Equal(new[] { "revert", "--no-edit", "--no-commit", "-m", "1", "abc123" }, recorder.Requests[1].Arguments);

            recorder.Requests.Clear();
            await repo.RebaseAsync("main", new RebaseOptions { AutoStash = true, Onto = "base" });
            Assert.Equal(new[] { "rebase", "--autostash", "--onto", "base", "main" }, recorder.Requests[1].Arguments);

            recorder.Requests.Clear();
            recorder.Responses.Enqueue(new GitCommandResult(0, "Removing temp.log\n", "", TimeSpan.Zero));
            var cleaned = await repo.Maintenance.CleanAsync(new CleanOptions { IncludeDirectories = true, OnlyIgnored = true, DryRun = true, PathSpec = new[] { "out/" } });
            Assert.Equal(new[] { "clean", "-n", "-d", "-X", "--", "out/" }, Assert.Single(recorder.Requests).Arguments);
            Assert.Equal(new[] { "temp.log" }, cleaned);

            // Sync wrapper wiring for new operations
            repo.Submodules.List();
            repo.Submodules.Update();
            repo.Submodules.Sync();
            repo.Worktrees.List();
            repo.Worktrees.Prune();
            repo.Maintenance.Clean();
            repo.Blame("a.txt");
            repo.AbortCherryPick();
            repo.ContinueCherryPick();
            repo.AbortRevert();
            repo.ContinueRevert();
            repo.AbortRebase();
            repo.ContinueRebase();
        }

        [Fact]
        public async Task MaintenanceOperations_BuildsExpectedGcPruneRepackFsckFlags()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Maintenance.GcAsync(new GcOptions { Auto = true, Aggressive = true, PruneExpire = "now" });
            Assert.Equal(new[] { "gc", "--auto", "--aggressive", "--prune=now" }, recorder.Requests[0].Arguments);

            recorder.Requests.Clear();
            await repo.Maintenance.GcAsync(new GcOptions { NoPrune = true });
            Assert.Equal(new[] { "gc", "--no-prune" }, Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Maintenance.PruneAsync(new PruneOptions { DryRun = true, Expire = "2.weeks.ago" });
            Assert.Equal(new[] { "prune", "--dry-run", "--expire=2.weeks.ago" }, Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Maintenance.RepackAsync(new RepackOptions { All = true, DeleteRedundantPacks = true, WriteBitmapIndex = true, Geometric = true });
            Assert.Equal(new[] { "repack", "-d", "--write-bitmap-index", "--geometric=2" }, Assert.Single(recorder.Requests).Arguments);

            recorder.Requests.Clear();
            await repo.Maintenance.FsckAsync(new FsckOptions { Full = true, Strict = true, ConnectivityOnly = true, NoDangling = true });
            Assert.Equal(new[] { "fsck", "--full", "--strict", "--connectivity-only", "--no-dangling" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task RawBatchAndMaintenance_BuildExpectedRequests()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: "git version 2.56.1.windows.1");
            var repo = recorder.CreateRepository(temp.Path);
            await repo.Diff.CompareRawAsync("a", "b", new DiffOptions { RenameDetection = RenameDetectionMode.Disabled, ContextLines = 2 });
            Assert.Equal(new[] { "diff", "--raw", "--no-abbrev", "-z", "--no-renames", "a", "b", "--" }, recorder.Requests[0].Arguments);
            var id = new Models.ObjectId(new string('a', 40));
            Assert.Empty(await repo.Objects.ReadBlobsBatchAsync(Array.Empty<Models.ObjectId>()));
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.Objects.ReadBlobsBatchAsync(new[] { id, id }));
            Assert.Equal(new[] { "cat-file", "--batch", "--buffer" }, recorder.Requests[1].Arguments);
            Assert.Equal(id.Sha + "\n", recorder.Requests[1].StandardInput);
            await repo.Commits.QuerySummariesAsync(new LogOptions { MaxCount = 2 });
            Assert.Equal(new[] { "log", "--format=%H%x00%s%x00%an%x00%aI", "-z", "--max-count=2", "--" }, recorder.Requests[2].Arguments);
            Assert.Equal(new Version(2, 56, 1), await repo.Maintenance.GetGitVersionAsync());
            await repo.Maintenance.RunAutoAsync();
            await repo.Maintenance.WriteMultiPackIndexAsync();
            Assert.Equal(new[] { "--version" }, recorder.Requests[3].Arguments);
            Assert.Equal(new[] { "maintenance", "run", "--auto" }, recorder.Requests[4].Arguments);
            Assert.Equal(new[] { "multi-pack-index", "write" }, recorder.Requests[5].Arguments);
        }

        [Fact]
        public async Task DiscoveryAndStatus_UseExactDirectoryAndCompatibleFlags()
        {
            using var temp = new Integration.TempDirectory();
            Directory.CreateDirectory(Path.Combine(temp.Path, ".git"));
            var recorder = new RecordingGitCommandExecutor(stdout: ".git\n");
            var options = new GitRepositoryOptions { CommandExecutor = recorder };
            Assert.True(await GitRepository.IsValidAsync(temp.Path, options));
            Assert.Equal(new[] { "rev-parse", "--git-dir" }, recorder.Requests[0].Arguments);
            var repo = recorder.CreateRepository(temp.Path);
            await repo.RetrieveStatusAsync(new StatusOptions { IncludeUntracked = false, IncludeIgnored = true });
            Assert.Contains("--untracked-files=all", recorder.Requests[1].Arguments);
            Assert.Contains("--ignored=matching", recorder.Requests[1].Arguments);
        }

        [Fact]
        public async Task CommitQueries_PropagateOperationalErrors()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(exitCode: 1, stderr: "fatal: unable to read repository");
            var repo = recorder.CreateRepository(temp.Path);
            await Assert.ThrowsAsync<Exceptions.GitException>(() => repo.Commits.LookupAsync("main"));
            await Assert.ThrowsAsync<Exceptions.GitException>(() => repo.Commits.ResolveIdAsync("main"));
            Assert.Equal(new[] { "rev-parse", "--verify", "--quiet", "main^{commit}" }, recorder.Requests[1].Arguments);
        }

        [Fact]
        public async Task HistoryAndIdentity_UseBoundedQueriesAndEffectiveConfig()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            repo.Commits.GetRecent(3);
            Assert.Contains("--max-count=3", recorder.Requests[0].Arguments);
            await repo.Commits.GetFileHistoryAsync("a[1]");
            Assert.Contains(":(literal)a[1]", recorder.Requests[1].Arguments);
            repo.Commits.GetRange("v1", "v2");
            Assert.Contains("v1..v2", recorder.Requests[2].Arguments);
            Assert.Null(repo.GetDefaultSignature());
            Assert.Equal(new[] { "config", "--null", "--get-regexp", "^user[.](name|email)$" }, recorder.Requests[3].Arguments);
            Assert.Throws<ArgumentOutOfRangeException>(() => repo.Commits.GetRecent(-1));
            Assert.Throws<ArgumentException>(() => repo.Commits.GetRange("--all", "HEAD"));
            Assert.Throws<ArgumentException>(() => repo.Commits.GetFileHistory(" "));
            Assert.Equal(4, recorder.Requests.Count);
        }

        [Fact]
        public async Task ConvenienceOperations_KeepPathspecsExplicitAndHonorTracking()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            var repo = recorder.CreateRepository(temp.Path);
            repo.StageByPathSpec("*.cs", new StageOptions { UpdateOnly = true });
            Assert.Equal(new[] { "add", "--update", "--", "*.cs" }, recorder.Requests[0].Arguments);
            await repo.UnstageByPathSpecAsync("*.cs");
            Assert.Equal(new[] { "restore", "--staged", "--", "*.cs" }, recorder.Requests[2].Arguments);
            recorder.Responses.Enqueue(new GitCommandResult(0, "refs/heads/topic\tteam\trefs/heads/shared\n", "", TimeSpan.Zero));
            await repo.Network.PushCurrentBranchAsync();
            Assert.Equal(new[] { "push", "--", "team", "refs/heads/topic:refs/heads/shared" }, recorder.Requests[4].Arguments);
            var options = new FetchOptions { Prune = true };
            repo.Network.FetchAll(options);
            Assert.False(options.AllRemotes);
            Assert.Equal(new[] { "fetch", "--prune", "--all" }, recorder.Requests[5].Arguments);
            Assert.Throws<ArgumentException>(() => repo.StageByPathSpec(" "));
            Assert.Throws<ArgumentException>(() => repo.Network.PushCurrentBranch(options: new PushOptions { Delete = true }));
            Assert.Equal(6, recorder.Requests.Count);
        }

        [Fact]
        public async Task TypedDiffAndCheckout_ForwardOptionsAndRejectAmbiguousInput()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);
            var id = new Models.ObjectId(new string('a', 40));
            var remote = new Models.Branch("origin/topic", "refs/remotes/origin/topic", id, true, false);
            await repo.CheckoutAsync(remote, new CheckoutOptions { Force = true });
            Assert.Equal(new[] { "checkout", "--force", remote.CanonicalName, "--" }, recorder.Requests[0].Arguments);
            Assert.Throws<ArgumentException>(() => repo.Checkout(id, new CheckoutOptions { CreateBranch = true }));
            var options = new DiffOptions { ChangeKinds = DiffFilter.Added | DiffFilter.Modified };
            repo.Diff.CompareFileNames(id, id, options);
            Assert.Contains("--diff-filter=AM", recorder.Requests[1].Arguments);
            options.DiffFilter = "D";
            Assert.Throws<ArgumentException>(() => repo.Diff.CompareFileNames(id, id, options));
            options.DiffFilter = null;
            options.ChangeKinds = (DiffFilter)512;
            Assert.Throws<ArgumentOutOfRangeException>(() => repo.Diff.CompareFileNames(null, null, options));
            repo.Reset(ResetMode.Mixed, null);
            Assert.Equal(3, recorder.Requests.Count);
        }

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
            failed.Requests.Clear();
            var token = new CancellationToken(true);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GitEnvironment.IsAvailableAsync(options, token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GitEnvironment.GetInfoAsync(options, token));
            Assert.Empty(failed.Requests);
        }

        [Fact]
        public async Task InvalidNetworkOptions_FailBeforeStartingGit()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var network = recorder.CreateRepository(temp.Path).Network;
            await Assert.ThrowsAsync<ArgumentException>(() => network.PullAsync(branchName: "topic"));
            Assert.Throws<ArgumentException>(() => network.Pull("origin", " "));
            Assert.Throws<ArgumentException>(() => network.Pull(options: new PullOptions
            {
                Rebase = true,
                FastForwardStrategy = FastForwardStrategy.FastForwardOnly
            }));
            Assert.Throws<ArgumentOutOfRangeException>(() => network.Pull(options: new PullOptions { FastForwardStrategy = (FastForwardStrategy)42 }));
            var fetch = new FetchOptions { AllRemotes = true, RefSpecs = new[] { "refs/heads/main" } };
            Assert.Throws<ArgumentException>(() => network.Fetch(null, fetch));
            Assert.Throws<ArgumentException>(() => network.Fetch("upstream", new FetchOptions { AllRemotes = true }));
            fetch.AllRemotes = false;
            Assert.Throws<ArgumentException>(() => network.Fetch(null, fetch));
            Assert.Throws<ArgumentOutOfRangeException>(() => network.Fetch("origin", new FetchOptions { Depth = 0 }));
            Assert.Throws<ArgumentException>(() => network.Push(options: new PushOptions { Force = true, ForceWithLease = true }));
            Assert.Throws<ArgumentException>(() => network.Push(options: new PushOptions { Delete = true }));
            Assert.Throws<ArgumentException>(() => network.Push("origin", "topic", new PushOptions { Delete = true, PushTags = true }));
            Assert.Throws<ArgumentException>(() => network.Push("origin", "topic", new PushOptions { Delete = true, SetUpstream = true }));
            Assert.Throws<ArgumentException>(() => network.Push("origin", "source:target", new PushOptions { Delete = true }));
            Assert.Empty(recorder.Requests);
        }

        private sealed class RecordingGitCommandExecutor : IGitCommandExecutor
        {
            private readonly int _exitCode;
            private readonly string _stdout;
            private readonly string _stderr;

            public List<GitCommandRequest> Requests { get; } = new();

            public Queue<GitCommandResult> Responses { get; } = new();

            public byte[] BinaryOutput { get; set; } = Array.Empty<byte>();

            // Argument tests start with an open context so discovery does not consume a recorded response.
            public GitRepository CreateRepository(string path, GitCredentials? credentials = null) =>
                new GitRepository(new Operations.GitRepositoryContext(path, this, credentials));

            public RecordingGitCommandExecutor(int exitCode = 0, string stdout = "", string stderr = "")
            {
                _exitCode = exitCode;
                _stdout = stdout;
                _stderr = stderr;
            }

            public Task<GitCommandResult> ExecuteAsync(
                GitCommandRequest request,
                CancellationToken cancellationToken = default)
            {
                Requests.Add(request);
                return Task.FromResult(Responses.Count > 0
                    ? Responses.Dequeue()
                    : new GitCommandResult(_exitCode, _stdout, _stderr, TimeSpan.Zero));
            }

            public Task<GitBinaryCommandResult> ExecuteBinaryAsync(
                GitCommandRequest request,
                CancellationToken cancellationToken = default)
            {
                Requests.Add(request);
                return Task.FromResult(new GitBinaryCommandResult(_exitCode, BinaryOutput, _stderr, TimeSpan.Zero));
            }

            public Task<GitCommandResult> ExecuteToStreamAsync(
                GitCommandRequest request,
                Stream standardOutputDestination,
                CancellationToken cancellationToken = default)
            {
                Requests.Add(request);
                return Task.FromResult(new GitCommandResult(_exitCode, string.Empty, _stderr, TimeSpan.Zero));
            }

            public async IAsyncEnumerable<string> StreamLinesAsync(
                GitCommandRequest request,
                [EnumeratorCancellation] CancellationToken cancellationToken = default)
            {
                Requests.Add(request);
                await Task.CompletedTask;
                yield break;
            }
        }
    }
}
