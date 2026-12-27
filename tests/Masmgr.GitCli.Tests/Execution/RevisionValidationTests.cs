using System;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;
using static Masmgr.GitCli.Tests.Execution.CommandValidation;

namespace Masmgr.GitCli.Tests.Execution
{
    public class RevisionValidationTests
    {
        public static TheoryData<string> InvalidTargets => new() { "", "   ", "\t", InvalidArgument };

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task Reset_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.ResetAsync(ResetMode.Hard, target));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task AddBranch_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Branches.AddAsync("topic", target, allowOverwrite: true));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task AddTag_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Tags.AddAsync("release", new TagOptions { Target = target, Force = true }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task AddAnnotatedTag_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Tags.AddAnnotatedAsync("release", "tag", options: new TagOptions { Target = target, Force = true }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task Checkout_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.CheckoutAsync("topic", new CheckoutOptions { CreateBranch = true, StartPoint = target }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task AddWorktree_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Worktrees.AddAsync("other", target));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task Rebase_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.RebaseAsync("main", new RebaseOptions { Onto = target }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task Blame_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.BlameAsync("file", new BlameOptions { RevisionSpec = target }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task Compare_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Diff.CompareAsync(target, "HEAD"));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task ComparePatch_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(repo => repo.Diff.ComparePatchAsync("HEAD", target));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task QueryCommits_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Commits.QueryByAsync(new LogOptions { IncludeReachableFrom = target }));

        [Theory]
        [MemberData(nameof(InvalidTargets))]
        public Task QuerySummaries_RejectsInvalidTarget(string target) =>
            AssertRejectedAsync<ArgumentException>(
                repo => repo.Commits.QuerySummariesAsync(new LogOptions { ExcludeReachableFrom = target }));
    }
}
