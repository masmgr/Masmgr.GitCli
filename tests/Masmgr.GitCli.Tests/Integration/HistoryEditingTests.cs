using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class HistoryEditingTests
    {
        [Fact]
        public async Task CherryPickAndRevert_UpdateHeadAndReportCommands()
        {
            using var temp = new TempDirectory();
            var traces = new ConcurrentBag<GitCommandTrace>();
            var repoOpts = new GitRepositoryOptions { CommandTracer = t => traces.Add(t) };

            var repo = await GitRepository.InitAsync(temp.Path, new InitOptions { InitialBranchName = "main" }, repoOpts);
            await repo.Config.SetAsync("user.name", "Main User");
            await repo.Config.SetAsync("user.email", "main@example.com");
            await repo.Config.SetAsync("commit.gpgsign", "false");

            var alice = new Signature("Alice", "alice@example.com", new DateTimeOffset(2026, 2, 1, 10, 0, 0, TimeSpan.Zero));
            var bob = new Signature("Bob", "bob@example.com", new DateTimeOffset(2026, 2, 2, 10, 0, 0, TimeSpan.Zero));

            var file = Path.Combine(temp.Path, "notes.txt");
            File.WriteAllText(file, "line1\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Alice adds line1", alice, alice);

            await repo.CheckoutAsync("feature", new CheckoutOptions { CreateBranch = true });
            File.WriteAllText(Path.Combine(temp.Path, "feat.txt"), "feature content\n");
            await repo.StageAllAsync();
            var featCommit = await repo.CommitAsync("Feature commit", bob, bob);

            await repo.CheckoutAsync("main");
            var cpResult = await repo.CherryPickAsync(featCommit.Sha, alice);
            Assert.Equal(MergeStatus.Committed, cpResult.Status);
            Assert.NotEqual(cpResult.PreviousHeadId, cpResult.ResultingHeadId);
            Assert.True(File.Exists(Path.Combine(temp.Path, "feat.txt")));

            var revResult = await repo.RevertAsync("HEAD", alice);
            Assert.Equal(MergeStatus.Committed, revResult.Status);
            Assert.Equal(cpResult.ResultingHeadId, revResult.PreviousHeadId);
            Assert.False(File.Exists(Path.Combine(temp.Path, "feat.txt")));

            // CommandTracer recorded commands
            Assert.NotEmpty(traces);
            Assert.All(traces, t => Assert.StartsWith("git ", t.Command));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Rebase_AutoStashConflictsPreserveTheAdvancedHead(bool useConfig)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            const string path = "local change.txt";
            var file = Path.Combine(temp.Path, path);
            File.WriteAllText(file, "base\n");
            await repo.StageAsync(path);
            var previous = await repo.CommitAsync("base");
            await repo.Branches.AddAsync("topic");

            File.WriteAllText(file, "upstream\n");
            await repo.StageAsync(path);
            var upstream = await repo.CommitAsync("upstream change");
            await repo.CheckoutAsync("topic");
            File.WriteAllText(file, "local\n");

            if (useConfig)
            {
                await repo.Config.SetAsync("rebase.autoStash", "true");
            }
            var result = await repo.RebaseAsync("main", new RebaseOptions { AutoStash = !useConfig });

            Assert.Equal(MergeStatus.Conflicts, result.Status);
            Assert.True(result.HasConflicts);
            Assert.False(result.RequiresCommit);
            Assert.Null(result.CommitId);
            Assert.Equal(previous.Id, result.PreviousHeadId);
            Assert.Equal(upstream.Id, result.ResultingHeadId);
            Assert.Equal(result.ResultingHeadId, await repo.Commits.ResolveIdAsync("HEAD"));
            Assert.Equal(path, Assert.Single(result.ConflictedFiles));
            Assert.Equal(path, Assert.Single((await repo.RetrieveStatusAsync()).Conflicted).FilePath);
            Assert.Single(await repo.Stashes.ListAsync());
        }

        [Fact]
        public async Task Rebase_ReplaysTopicChangesOntoMain()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var empty = new CommitOptions { AllowEmptyCommit = true };
            await repo.CommitAsync("base", options: empty);
            await repo.CommitAsync("second", options: empty);
            var main = await repo.CommitAsync("third", options: empty);

            var bob = new Signature("Bob", "bob@example.com", new DateTimeOffset(2026, 2, 2, 10, 0, 0, TimeSpan.Zero));
            await repo.CheckoutAsync("topic", new CheckoutOptions { CreateBranch = true, StartPoint = "HEAD~2" });

            File.WriteAllText(Path.Combine(temp.Path, "topic.txt"), "topic\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("Topic commit", bob, bob);

            var rebaseResult = await repo.RebaseAsync("main");
            Assert.Equal(MergeStatus.Rebased, rebaseResult.Status);
            var rebased = await repo.Commits.LookupAsync("HEAD");
            Assert.Equal(main.Id, Assert.Single(rebased!.Parents));
            Assert.True(File.Exists(Path.Combine(temp.Path, "topic.txt")));
        }
    }
}
