using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Models;
using GitWrapper.Options;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    public class RepositoryRegressionTests
    {
        [Theory]
        [InlineData("invalid-ref-value")]
        [InlineData("1111111111111111111111111111111111111111")]
        public async Task BrokenHead_DoesNotUnstageTrackedFiles(string brokenRef)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var path = Path.Combine(temp.Path, "tracked");
            File.WriteAllText(path, "original");
            await repo.StageAsync("tracked");
            await repo.CommitAsync("initial");
            File.WriteAllText(path, "staged");
            await repo.StageAsync("tracked");
            var listIndex = new[] { "ls-files", "--stage" };
            var before = (await repo.ExecuteRawAsync(listIndex)).StandardOutput;
            Assert.NotEmpty(before);

            File.WriteAllText(Path.Combine(temp.Path, ".git", "refs", "heads", "main"), brokenRef + "\n");
            await Assert.ThrowsAnyAsync<GitException>(() => repo.UnstageAsync("tracked"));
            Assert.Equal(before, (await repo.ExecuteRawAsync(listIndex)).StandardOutput);
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Commits.ResolveIdAsync("HEAD"));
        }

        [Fact]
        public async Task ConfigGet_DistinguishesAbsentEmptyAndInvalidKeys()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            Assert.Null(await repo.Config.GetAsync("test.missing", ConfigurationLevel.Local));
            await repo.Config.SetAsync("test.empty", string.Empty);
            Assert.Equal(string.Empty, repo.Config.Get("test.empty", ConfigurationLevel.Local));
            var error = await Assert.ThrowsAsync<GitException>(() => repo.Config.GetAsync("noSection"));
            Assert.NotEmpty(error.StandardError);
        }

        [Fact]
        public async Task NoCommitMerge_OptionLookingMessageStillRequiresCommitForIdenticalTrees()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var empty = new CommitOptions { AllowEmptyCommit = true };
            await repo.CommitAsync("base", options: empty);
            await repo.CheckoutAsync("topic", new CheckoutOptions { CreateBranch = true });
            await repo.CommitAsync("same tree", options: empty);
            await repo.CheckoutAsync("main");

            var result = await repo.MergeAsync("topic", options: new MergeOptions
            {
                CommitOnSuccess = false,
                FastForwardStrategy = FastForwardStrategy.NoFastForward,
                Message = "--squash"
            });

            Assert.True(File.Exists(Path.Combine(temp.Path, ".git", "MERGE_HEAD")));
            Assert.Equal(MergeStatus.PendingCommit, result.Status);
            Assert.True(result.RequiresCommit);
        }

        [Fact]
        public async Task OpenFrom_IgnoresEmptyNestedGitDirectory()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var nested = Path.Combine(temp.Path, "sub");
            Directory.CreateDirectory(Path.Combine(nested, ".git"));
            var opened = await GitRepository.OpenFromAsync(nested);
            Assert.Equal(repo.WorkingDirectory, opened.WorkingDirectory);
            Assert.False(await GitRepository.IsValidAsync(nested));
            File.WriteAllText(Path.Combine(nested, "file"), "data");
            await opened.StageAsync("sub/file");
            Assert.Equal("sub/file", Assert.Single(repo.RetrieveStatus().AllStaged).FilePath);
        }

        [Fact]
        [Trait("Category", "Concurrency")]
        public async Task RawRemoteWrite_WaitsForActiveReaders()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var nested = Path.Combine(temp.Path, "sub");
            Directory.CreateDirectory(Path.Combine(nested, ".git"));
            var writer = await GitRepository.OpenFromAsync(nested);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var args = new[] { "remote", "-v", "add", "other", "../other" };
            await using (var log = repo.Commits.StreamAsync(cancellationToken: deadline.Token).GetAsyncEnumerator())
            {
                Assert.True(await log.MoveNextAsync());
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    writer.ExecuteRawAsync(args, cancellationToken: stop.Token));
            }
            Assert.Empty(await repo.Remotes.ListAsync(deadline.Token));
            await writer.ExecuteRawAsync(args, cancellationToken: deadline.Token);
            Assert.Single(await repo.Remotes.ListAsync(deadline.Token));
        }

        [Theory]
        [InlineData("remote")]
        [InlineData("worktree")]
        [InlineData("stash")]
        public async Task RawSingleArgument_ReachesGit(string command)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var result = await repo.ExecuteRawAsync(new[] { command }, false);
            Assert.True(result.IsSuccess || command == "worktree");
        }

        [Theory]
        [InlineData("pull.rebase", "true", MergeStatus.Rebased)]
        [InlineData("branch.main.rebase", "true", MergeStatus.Rebased)]
        [InlineData("pull.rebase", "false", MergeStatus.NonFastForward)]
        public async Task Pull_ReportsConfiguredIntegration(string key, string value, MergeStatus expected)
        {
            using var source = new TempDirectory();
            using var target = new TempDirectory();
            var origin = await TempDirectory.CreateInitializedRepoAsync(source.Path);
            await origin.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            var repo = await GitRepository.CloneAsync(source.Path, target.Path);
            await repo.Config.SetAsync("user.name", "Test User");
            await repo.Config.SetAsync("user.email", "test@example.com");
            await repo.Config.SetAsync("commit.gpgsign", "false");
            await repo.Config.SetAsync(key, value);
            File.WriteAllText(Path.Combine(source.Path, "upstream"), "one");
            await origin.StageAllAsync();
            await origin.CommitAsync("upstream");
            File.WriteAllText(Path.Combine(target.Path, "local"), "two");
            await repo.StageAllAsync();
            await repo.CommitAsync("local");
            Assert.Equal(expected, (await repo.Network.PullAsync()).Status);
        }

        [Fact]
        public async Task Stash_MessageContainingNoChangesTextStillReturnsCreatedEntry()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            File.WriteAllText(Path.Combine(temp.Path, "file"), "content");
            await repo.StageAllAsync();
            var created = await repo.Stashes.AddAsync("No local changes to save");
            Assert.NotNull(created);
            Assert.Equal(created.Id, Assert.Single(await repo.Stashes.ListAsync()).Id);
            Assert.Null(await repo.Stashes.AddAsync());
        }

        [Fact]
        public async Task Tags_PreserveControlCharactersAcrossMultipleRecords()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            const string message = "part1\u001fpart2\npart3\u001epart4";
            var tag = await repo.Tags.AddAnnotatedAsync("a", message);
            Assert.Equal(message, tag.AnnotationMessage);
            await repo.Tags.AddAsync("b");
            var tags = await repo.Tags.ListAsync();
            Assert.Equal(2, tags.Count);
            Assert.Equal(message, Assert.Single(tags, t => t.IsAnnotated).AnnotationMessage);
            Assert.Equal("b", Assert.Single(tags, t => !t.IsAnnotated).FriendlyName);
        }

        [Fact]
        public async Task InvalidLiteralPath_CannotReadOrStageAnotherFile()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "sample.txt");
            File.WriteAllText(file, "base");
            await repo.StageAllAsync();
            await repo.CommitAsync("base");
            File.WriteAllText(file, "changed");

            const string invalid = "sample.txt\0other";
            await Assert.ThrowsAsync<ArgumentException>(() => repo.Objects.ReadFileTextAsync("HEAD", invalid));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.StageAsync(invalid));
            Assert.Empty((await repo.RetrieveStatusAsync()).AllStaged);
        }

        [Fact]
        public async Task ExistingConflicts_DoNotMaskBadRevisions()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "conflict.txt");
            async Task CommitTextAsync(string content)
            {
                File.WriteAllText(file, content);
                await repo.StageAllAsync();
                await repo.CommitAsync(content);
            }

            await CommitTextAsync("original");
            await repo.Branches.AddAsync("feature");
            await CommitTextAsync("main");
            await repo.CheckoutAsync("feature");
            await CommitTextAsync("feature");
            await repo.CheckoutAsync("main");

            var result = await repo.MergeAsync("feature");
            Assert.Equal(MergeStatus.Conflicts, result.Status);
            Assert.Equal("conflict.txt", Assert.Single(result.ConflictedFiles));
            var error = await Assert.ThrowsAnyAsync<GitException>(() => repo.CherryPickAsync("no-such-commit"));
            Assert.Contains("no-such-commit", error.StandardError);
            await Assert.ThrowsAnyAsync<GitException>(() => repo.RevertAsync("no-such-commit"));
            await repo.AbortMergeAsync();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DetachedMarkerAsBranchName_AgreesAcrossHeadQueries(bool committed)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path, "(detached)");
            if (committed)
            {
                await repo.CommitAsync("initial", options: new CommitOptions { AllowEmptyCommit = true });
            }

            var snapshot = await repo.GetSnapshotAsync();
            Assert.False((await repo.GetInfoAsync()).IsHeadDetached);
            Assert.False(snapshot.Info.IsHeadDetached);
            Assert.Equal(!committed, snapshot.Info.IsHeadUnborn);
            Assert.Equal("refs/heads/(detached)", snapshot.Head!.CanonicalName);
            Assert.Equal((await repo.GetHeadAsync())!.CanonicalName, snapshot.Head.CanonicalName);
            Assert.Equal("(detached)", snapshot.Status!.BranchName);
            Assert.Equal("(detached)", (await repo.RetrieveStatusAsync()).BranchName);
            Assert.Equal(snapshot.Status.HeadCommitId, snapshot.Head.TipId);
        }

        [Fact]
        public async Task BlameContent_PreservesEmbeddedCarriageReturn()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, "lines.txt"), "first\rsecond\nlast\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("embedded CR");

            var lines = await repo.BlameAsync("lines.txt");
            Assert.Equal(2, lines.Count);
            Assert.Equal("first\rsecond", lines[0].LineContent);
            Assert.Equal("last", lines[1].LineContent);
        }
    }
}
