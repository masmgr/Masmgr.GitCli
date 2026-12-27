using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class ExtendedOperationsIntegrationTests
    {
        [Fact]
        public async Task WorktreeBeforeFirstCommit_HasBranchAndNoHeadId()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var tree = Assert.Single(await repo.Worktrees.ListAsync());
            Assert.Equal("main", tree.BranchName);
            Assert.Null(tree.HeadId);
        }

        [Fact]
        public async Task StreamedHistory_MatchesBufferedVerbatimMessages()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var options = new CommitOptions { AllowEmptyCommit = true, PrettifyMessage = false };
            var messages = new[] { "first\r\n\r\nbody\r\n", "second\n\n終\rline\n\n", "last\r\n\r\n" + new string('字', 40000) };
            foreach (var message in messages)
            {
                await repo.CommitAsync(message, options: options);
            }

            var buffered = await repo.Commits.GetRecentAsync(messages.Length);
            Assert.Equal(Enumerable.Reverse(messages), buffered.Select(commit => commit.Message));
            var index = 0;
            await foreach (var commit in repo.Commits.StreamAsync())
            {
                Assert.Equal(buffered[index].Id, commit.Id);
                Assert.Equal(buffered[index].MessageShort, commit.MessageShort);
                Assert.Equal(buffered[index].Message, commit.Message);
                index++;
            }
            Assert.Equal(buffered.Count, index);
        }

        [Fact]
        public async Task MergeStatus_UsesCommitIdsEvenWhenFileNamesContainStatusText()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;
            File.WriteAllText(Path.Combine(temp.Path, "file"), "start");
            await repo.StageAllAsync();
            await repo.CommitAsync("initial", sig, sig);
            await repo.CheckoutAsync("feature", new CheckoutOptions { CreateBranch = true });
            File.WriteAllText(Path.Combine(temp.Path, "Already up to date"), "change");
            await repo.StageAllAsync();
            await repo.CommitAsync("Fast-forward", sig, sig);
            await repo.CheckoutAsync("main");
            Assert.Equal(MergeStatus.FastForward, (await repo.MergeAsync("feature", sig)).Status);
            Assert.Equal(MergeStatus.UpToDate, (await repo.MergeAsync("feature", sig)).Status);

            await repo.CheckoutAsync("feature");
            File.WriteAllText(Path.Combine(temp.Path, "Fast-forward"), "change");
            await repo.StageAllAsync();
            await repo.CommitAsync("next", sig, sig);
            await repo.CheckoutAsync("main");
            var pending = await repo.MergeAsync("feature", sig, new MergeOptions
            {
                FastForwardStrategy = FastForwardStrategy.NoFastForward,
                CommitOnSuccess = false
            });
            Assert.Equal(MergeStatus.PendingCommit, pending.Status);
            Assert.True(pending.RequiresCommit);
            Assert.Equal(pending.PreviousHeadId, pending.ResultingHeadId);
        }

        [Fact]
        public async Task RefLookups_ConfigAndGeometricRepack_RespectGitSemantics()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var unborn = await repo.GetHeadAsync();
            Assert.NotNull(unborn);
            Assert.Null(unborn.TipId);
            Assert.Equal("main", unborn.FriendlyName);
            Assert.Equal("refs/heads/main", unborn.CanonicalName);
            Assert.True(unborn.IsCurrentRepositoryHead);
            File.WriteAllText(Path.Combine(temp.Path, "file"), "content");
            await repo.StageAllAsync();
            await repo.CommitAsync("initial", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            Assert.Equal("main", (await repo.Tags.AddAsync("main")).FriendlyName);
            Assert.Equal("main", (await repo.GetHeadAsync())!.FriendlyName);
            await repo.Tags.AddAsync("release/v1");
            Assert.Null(await repo.Tags.GetAsync("release"));
            Assert.Equal("release/v1", (await repo.Branches.AddAsync("release/v1")).FriendlyName);
            Assert.Null(await repo.Branches.GetAsync("release"));
            Assert.Equal("refs/tags/main", (await repo.Tags.GetAsync("refs/tags/main"))!.CanonicalName);

            await repo.Config.SetAsync("example.key", "one\n\n");
            Assert.Equal("one\n\n", await repo.Config.GetAsync("example.key"));
            await repo.ExecuteRawAsync(new[] { "config", "--add", "example.key", "two" });
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Config.UnsetAsync("example.key"));
            Assert.Equal("two", await repo.Config.GetAsync("example.key"));
            await repo.Maintenance.RepackAsync(new RepackOptions { Geometric = true });
        }

        [Fact]
        public async Task StreamingAndBatch_PreserveRecordBoundariesAndErrors()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await foreach (var _ in repo.Commits.StreamAsync())
            {
                Assert.Fail("Unborn HEAD should yield no commits.");
            }

            File.WriteAllText(Path.Combine(temp.Path, "topic"), "content");
            await repo.StageAllAsync();
            const string message = "subject\u001ftext\n\n<<<GITWRAPPER_COMMIT_END>>>\n\ntail\u001fend";
            await repo.CommitAsync(message, TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            Assert.Equal(message + "\n", Assert.Single(await repo.Commits.QueryByAsync()).Message);
            var messages = new System.Collections.Generic.List<string>();
            await foreach (var commit in repo.Commits.StreamAsync())
            {
                messages.Add(commit.Message);
            }

            Assert.Equal(message + "\n", Assert.Single(messages));
            await Assert.ThrowsAnyAsync<GitException>(async () =>
            {
                await foreach (var _ in repo.Commits.StreamAsync(new LogOptions { IncludeReachableFrom = "missing" })) { }
            });
            var files = await repo.Objects.ReadFilesBatchAsync("HEAD", new[] { "missing\nHEAD:topic", "absent", "topic" });
            Assert.Null(files["missing\nHEAD:topic"]);
            Assert.Null(files["absent"]);
            Assert.NotNull(files["topic"]);
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ReadFilesBatchAsync("HEAD\nHEAD", new[] { "topic" }));
        }

        [Fact]
        public async Task RevisionLookup_DoesNotFallBackToAPath()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, "topic"), "content");
            await repo.StageAllAsync();
            await repo.CommitAsync("initial", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            Assert.Null(await repo.Commits.LookupAsync("topic"));
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Commits.QueryByAsync(new LogOptions { IncludeReachableFrom = "topic" }));
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Diff.CompareAsync("topic"));
        }

        [Fact]
        public async Task CheckoutAndIndex_ProtectUnrelatedFiles()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var literal = Path.Combine(temp.Path, "a[1].txt");
            var sibling = Path.Combine(temp.Path, "a1.txt");
            File.WriteAllText(literal, "one");
            File.WriteAllText(sibling, "two");
            await repo.StageAsync("a[1].txt");
            Assert.Equal("a[1].txt", Assert.Single((await repo.RetrieveStatusAsync()).AllStaged).FilePath);
            await repo.StageAllAsync();
            await repo.UnstageAsync("a[1].txt");
            Assert.Equal("a1.txt", Assert.Single((await repo.RetrieveStatusAsync()).AllStaged).FilePath);
            await repo.StageAllAsync();
            await repo.CommitAsync("initial", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
            File.WriteAllText(sibling, "edited");
            await Assert.ThrowsAnyAsync<GitException>(() => repo.CheckoutAsync("a1.txt"));
            File.WriteAllText(literal, "edited");
            await repo.CheckoutPathsAsync("HEAD", new[] { "a[1].txt" });
            Assert.Equal("one", File.ReadAllText(literal));
            Assert.Equal("edited", File.ReadAllText(sibling));
            await repo.Index.RemoveAsync(new[] { "a[1].txt" }, force: true);
            Assert.False(File.Exists(literal));
            Assert.Equal("edited", File.ReadAllText(sibling));
        }

        [Fact]
        public async Task IndexOperations_UnstageCommittedRepoStatusOptionsStageOptionsAndCachedRemove()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(temp.Path, ".gitignore"), "*.log\n");
            File.WriteAllText(Path.Combine(temp.Path, "tracked.txt"), "v1\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Initial", sig, sig);

            // Modify tracked file, stage it, then unstage via `git restore --staged` (non-unborn HEAD path)
            File.WriteAllText(Path.Combine(temp.Path, "tracked.txt"), "v2\n");
            await repo.StageAsync("tracked.txt");
            Assert.Contains((await repo.RetrieveStatusAsync()).Staged, e => e.FilePath == "tracked.txt");

            await repo.UnstageAsync("tracked.txt");
            var afterUnstage = await repo.RetrieveStatusAsync();
            Assert.Empty(afterUnstage.Staged);
            Assert.Contains(afterUnstage.Modified, e => e.FilePath == "tracked.txt");

            // StatusOptions: IncludeIgnored, IncludeUntracked=false, PathSpec
            File.WriteAllText(Path.Combine(temp.Path, "debug.log"), "ignored\n");
            File.WriteAllText(Path.Combine(temp.Path, "untracked.txt"), "new\n");

            var withIgnored = await repo.RetrieveStatusAsync(new StatusOptions { IncludeIgnored = true });
            Assert.Contains(withIgnored.Ignored, e => e.FilePath == "debug.log");

            var withoutUntracked = await repo.RetrieveStatusAsync(new StatusOptions { IncludeUntracked = false });
            Assert.Empty(withoutUntracked.Untracked);
            Assert.Contains(withoutUntracked.Modified, e => e.FilePath == "tracked.txt");

            var pathFiltered = await repo.RetrieveStatusAsync(new StatusOptions { PathSpec = new[] { "untracked.txt" } });
            Assert.Single(pathFiltered.Entries);
            Assert.Equal("untracked.txt", pathFiltered.Entries[0].FilePath);

            // StageOptions: UpdateOnly skips untracked files
            await repo.StageAsync(".", new StageOptions { UpdateOnly = true });
            var afterUpdateStage = await repo.RetrieveStatusAsync();
            Assert.Contains(afterUpdateStage.Staged, e => e.FilePath == "tracked.txt");
            Assert.Contains(afterUpdateStage.Untracked, e => e.FilePath == "untracked.txt");

            // StageOptions: IncludeIgnored (--force)
            await repo.StageAsync("debug.log", new StageOptions { IncludeIgnored = true });
            Assert.Contains((await repo.RetrieveStatusAsync()).Added, e => e.FilePath == "debug.log");

            // RemoveAsync with removeFromWorkingDirectory: false (--cached) keeps file on disk
            await repo.Index.RemoveAsync(new[] { "debug.log" }, removeFromWorkingDirectory: false, force: true);
            Assert.True(File.Exists(Path.Combine(temp.Path, "debug.log")));
        }

        [Fact]
        public async Task CommitOperations_OptionsLogFiltersUnbornAndMissingLookup()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

            // Unborn repository returns empty log and null lookup
            Assert.Empty(await repo.Commits.QueryByAsync());
            Assert.Null(await repo.Commits.LookupAsync("nonexistent-ref"));

            var alice = new Signature("Alice", "alice@example.com", new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero));
            var bob = new Signature("Bob", "bob@example.com", new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero));

            // AllowEmptyCommit
            var c1 = await repo.CommitAsync("Empty initial", alice, alice, new CommitOptions { AllowEmptyCommit = true });

            File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "a1\n");
            await repo.StageAllAsync();
            var c2 = await repo.CommitAsync("Add a.txt", bob, bob);

            // AmendPreviousCommit
            var c2Amended = await repo.CommitAsync("Add a.txt (amended)", bob, bob, new CommitOptions { AmendPreviousCommit = true });
            Assert.NotEqual(c2.Id, c2Amended.Id);
            Assert.Equal("Add a.txt (amended)", c2Amended.MessageShort);

            File.WriteAllText(Path.Combine(temp.Path, "b.txt"), "b1\n");
            await repo.StageAllAsync();
            var c3 = await repo.CommitAsync("Add b.txt", alice, alice);

            // LogOptions: MaxCount & Skip
            var paged = await repo.Commits.QueryByAsync(new LogOptions { MaxCount = 1, Skip = 1 });
            Assert.Single(paged);
            Assert.Equal(c2Amended.Id, paged[0].Id);

            // LogOptions: AuthorPattern
            var bobCommits = await repo.Commits.QueryByAsync(new LogOptions { AuthorPattern = "Bob" });
            Assert.Single(bobCommits);
            Assert.Equal(c2Amended.Id, bobCommits[0].Id);

            // LogOptions: Range ExcludeReachableFrom..IncludeReachableFrom
            var range = await repo.Commits.QueryByAsync(new LogOptions
            {
                ExcludeReachableFrom = c1.Sha,
                IncludeReachableFrom = c3.Sha
            });
            Assert.Equal(2, range.Count);

            // LogOptions: PathSpec
            var aHistory = await repo.Commits.QueryByAsync(new LogOptions { PathSpec = new[] { "a.txt" } });
            Assert.Single(aHistory);
            Assert.Equal(c2Amended.Id, aHistory[0].Id);
        }

        [Fact]
        public async Task BranchesCheckoutMergeModesDetachedHeadAndResetSoftMixed()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var file = Path.Combine(temp.Path, "file.txt");
            File.WriteAllText(file, "v1\n");
            await repo.StageAllAsync();
            var c1 = await repo.CommitAsync("C1", sig, sig);

            // CheckoutPathsAsync restores modified file from HEAD
            File.WriteAllText(file, "dirty\n");
            await repo.CheckoutPathsAsync("HEAD", new[] { "file.txt" });
            Assert.Equal("v1", File.ReadAllText(file).Trim());

            // Detached HEAD detection
            await repo.CheckoutAsync(c1.Sha);
            var detachedInfo = await repo.GetInfoAsync();
            Assert.True(detachedInfo.IsHeadDetached);
            var detachedHead = await repo.GetHeadAsync();
            Assert.Equal(c1.Id, detachedHead?.TipId);

            await repo.CheckoutAsync("main");

            // Branch Rename and Remove (normal & force)
            await repo.Branches.AddAsync("temp-branch");
            var renamed = await repo.Branches.RenameAsync("temp-branch", "renamed-branch");
            Assert.Equal("renamed-branch", renamed.FriendlyName);

            await repo.CheckoutAsync("renamed-branch");
            File.WriteAllText(Path.Combine(temp.Path, "branch-only.txt"), "data\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Branch commit", sig, sig);

            await repo.CheckoutAsync("main");
            // Non-fast-forward merge (--no-ff) creates merge commit with 2 parents
            var noFfResult = await repo.MergeAsync("renamed-branch", sig, new MergeOptions
            {
                FastForwardStrategy = FastForwardStrategy.NoFastForward,
                Message = "Merge renamed-branch"
            });
            Assert.Equal(MergeStatus.NonFastForward, noFfResult.Status);
            var mergeCommit = await repo.Commits.LookupAsync("HEAD");
            Assert.Equal(2, mergeCommit?.Parents.Count);

            // Merging already-merged branch returns UpToDate
            var upToDate = await repo.MergeAsync("renamed-branch", sig);
            Assert.Equal(MergeStatus.UpToDate, upToDate.Status);

            await repo.Branches.RemoveAsync("renamed-branch");
            Assert.Null(await repo.Branches.GetAsync("renamed-branch"));

            // Diverged branch + FastForwardOnly throws NonFastForwardException
            await repo.Branches.AddAsync("diverged", c1.Sha);
            await repo.CheckoutAsync("diverged");
            File.WriteAllText(Path.Combine(temp.Path, "div.txt"), "div\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Diverged commit", sig, sig);

            await repo.CheckoutAsync("main");
            await Assert.ThrowsAsync<NonFastForwardException>(() =>
                repo.MergeAsync("diverged", sig, new MergeOptions { FastForwardStrategy = FastForwardStrategy.FastForwardOnly }));

            // Force delete unmerged branch
            await repo.Branches.RemoveAsync("diverged", force: true);

            // Reset Soft keeps changes staged; Reset Mixed unstages but keeps working tree
            File.WriteAllText(file, "v2\n");
            await repo.StageAllAsync();
            var beforeReset = await repo.Commits.LookupAsync("HEAD");
            await repo.CommitAsync("C_to_reset", sig, sig);

            await repo.ResetAsync(ResetMode.Soft, beforeReset!.Sha);
            Assert.Contains((await repo.RetrieveStatusAsync()).Staged, e => e.FilePath == "file.txt");

            await repo.CommitAsync("C_to_reset_mixed", sig, sig);
            await repo.ResetAsync(ResetMode.Mixed, beforeReset.Sha);
            var afterMixed = await repo.RetrieveStatusAsync();
            Assert.Empty(afterMixed.Staged);
            Assert.Contains(afterMixed.Modified, e => e.FilePath == "file.txt");
        }

        [Fact]
        public async Task DiffStagedCommitRangeRemotesStashesAndConfig()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            var f1 = Path.Combine(temp.Path, "one.txt");
            var bin = Path.Combine(temp.Path, "data.bin");
            File.WriteAllText(f1, "a\nb\n");
            await repo.StageAllAsync();
            var c1 = await repo.CommitAsync("C1", sig, sig);

            // Staged diff (--cached) including binary file
            File.WriteAllText(f1, "a\nb\nc\n");
            File.WriteAllBytes(bin, new byte[] { 0x00, 0x01, 0x02, 0xFF, 0x00 });
            await repo.StageAllAsync();

            var stagedDiff = await repo.Diff.CompareAsync(options: new DiffOptions { Staged = true });
            Assert.Equal(2, stagedDiff.Files.Count);
            Assert.Contains(stagedDiff.Files, d => d.Path == "data.bin" && d.IsBinary);
            Assert.Equal(1, stagedDiff.Files.Single(d => d.Path == "one.txt").LinesAdded);

            var c2 = await repo.CommitAsync("C2", sig, sig);

            // Commit-to-commit diff with PathSpec
            var rangeDiff = await repo.Diff.CompareAsync(c1.Sha, c2.Sha, new DiffOptions { PathSpec = new[] { "one.txt" } });
            Assert.Single(rangeDiff.Files);
            Assert.Equal("one.txt", rangeDiff.Files[0].Path);

            // Remotes CRUD
            var added = await repo.Remotes.AddAsync("upstream", "https://example.com/a.git");
            Assert.Equal("upstream", added.Name);
            await repo.Remotes.UpdateUrlAsync("upstream", "https://example.com/b.git");
            await repo.Remotes.UpdateUrlAsync("upstream", "git@example.com:b.git", pushUrlOnly: true);

            var fetchedRemote = await repo.Remotes.GetAsync("upstream");
            Assert.Equal("https://example.com/b.git", fetchedRemote?.Url);
            Assert.Equal("git@example.com:b.git", fetchedRemote?.PushUrl);

            await repo.Remotes.RemoveAsync("upstream");
            Assert.Null(await repo.Remotes.GetAsync("upstream"));

            // Stashes: empty returns null, IncludeUntracked, Apply, Remove, Clear
            Assert.Null(await repo.Stashes.AddAsync("nothing"));

            File.WriteAllText(Path.Combine(temp.Path, "untracked-stash.txt"), "u\n");
            var st1 = await repo.Stashes.AddAsync("with untracked", new StashOptions { IncludeUntracked = true });
            Assert.NotNull(st1);
            Assert.False(File.Exists(Path.Combine(temp.Path, "untracked-stash.txt")));

            await repo.Stashes.ApplyAsync(0);
            Assert.True(File.Exists(Path.Combine(temp.Path, "untracked-stash.txt")));
            Assert.Single(await repo.Stashes.ListAsync());

            await repo.Stashes.RemoveAsync(0);
            Assert.Empty(await repo.Stashes.ListAsync());

            File.WriteAllText(Path.Combine(temp.Path, "clear-me.txt"), "c\n");
            await repo.Stashes.AddAsync("to clear", new StashOptions { IncludeUntracked = true });
            await repo.Stashes.ClearAsync();
            Assert.Empty(await repo.Stashes.ListAsync());

            // Config: ListAsync and idempotent UnsetAsync on missing key
            await repo.Config.SetAsync("gitwrapper.test", "ok", ConfigurationLevel.Local);
            var localConfigs = await repo.Config.ListAsync(ConfigurationLevel.Local);
            Assert.Contains(localConfigs, c => c.Key == "gitwrapper.test" && c.Value == "ok");
            await repo.Config.UnsetAsync("gitwrapper.never-existed", ConfigurationLevel.Local);

            // ExecuteRawAsync
            var raw = await repo.ExecuteRawAsync(new[] { "rev-parse", "--short", "HEAD" });
            Assert.True(raw.IsSuccess);
            Assert.False(string.IsNullOrWhiteSpace(raw.StandardOutput));
        }
    }
}
