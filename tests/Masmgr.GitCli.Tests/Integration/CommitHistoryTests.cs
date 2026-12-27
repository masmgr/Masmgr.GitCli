using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class CommitHistoryTests
    {
        [Fact]
        public async Task ImplicitHistory_IsEmptyBeforeTheFirstCommitAcrossReadModes()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path, "main\u3000");
            Assert.Null(await repo.Commits.LookupAsync("nonexistent-ref"));
            Assert.Empty(await repo.Commits.QueryByAsync());
            Assert.Empty(await repo.Commits.QuerySummariesAsync());
            await using var stream = repo.Commits.StreamAsync().GetAsyncEnumerator();
            Assert.False(await stream.MoveNextAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task InvalidExplicitRevision_CannotMimicAnUnbornHead(bool committed)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            if (committed)
            {
                await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            }

            var options = new LogOptions { IncludeReachableFrom = "does not have any commits yet" };
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Commits.QueryByAsync(options));
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Commits.QuerySummariesAsync(options));
            await using var stream = repo.Commits.StreamAsync(options).GetAsyncEnumerator();
            await Assert.ThrowsAnyAsync<GitException>(() => stream.MoveNextAsync().AsTask());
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
        public async Task QuerySummaries_MaxCountReturnsOnlyTheLatestSubjectAndId()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var empty = new CommitOptions { AllowEmptyCommit = true };
            await repo.CommitAsync("base", options: empty);
            var commit = await repo.CommitAsync("second\n\nbody", options: empty);

            var summary = Assert.Single(repo.Commits.QuerySummaries(new LogOptions { MaxCount = 1 }));
            Assert.Equal("second", summary.Subject);
            Assert.Equal(commit.Id, summary.Id);
        }

        [Fact]
        public async Task LogFilters_RespectAmendedCommitsAuthorRangeAndPath()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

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
        public async Task SingleCommitQueries_RejectRevisionSetsAndPeelTags()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var empty = new CommitOptions { AllowEmptyCommit = true };
            var first = repo.Commit("one", options: empty);
            repo.Tags.AddAnnotated("start", "release", first);
            repo.Commit("two", options: empty);
            foreach (var revision in new[] { "HEAD~1..HEAD", "HEAD~1...HEAD", "^HEAD", "HEAD^!", "HEAD^@", "missing" })
            {
                Assert.Null(await repo.Commits.ResolveIdAsync(revision));
                Assert.Null(await repo.LookupCommitAsync(revision));
            }

            foreach (var revision in new[] { "HEAD~1", "start", first.Id.ShortSha, "HEAD^{/o..}" })
            {
                Assert.Equal(first.Id, repo.Commits.ResolveId(revision));
                Assert.Equal(first.Id, repo.LookupCommit(revision)!.Id);
            }

            Assert.Single(repo.Commits.GetRange("start", "HEAD"));
        }

        [Fact]
        public async Task UnstagedDeletion_ThrowsEmptyCommitException()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "tracked.txt");
            File.WriteAllText(file, "tracked");
            repo.StageAll();
            repo.Commit("initial");
            File.Delete(file);
            await Assert.ThrowsAsync<EmptyCommitException>(() => repo.CommitAsync("unstaged deletion"));
        }
    }
}
