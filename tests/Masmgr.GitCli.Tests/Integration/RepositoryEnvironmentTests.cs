using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    // Environment variables are shared by every test running in the same process.
    [CollectionDefinition(nameof(RepositoryEnvironmentTests), DisableParallelization = true)]
    public class RepositoryEnvironmentTestGroup { }

    [Collection(nameof(RepositoryEnvironmentTests))]
    public class RepositoryEnvironmentTests
    {
        [Theory]
        [InlineData("GIT_LITERAL_PATHSPECS")]
        [InlineData("GIT_GLOB_PATHSPECS")]
        [InlineData("GIT_NOGLOB_PATHSPECS")]
        [InlineData("GIT_ICASE_PATHSPECS")]
        public async Task InheritedPathspecSettings_DoNotChangeLiteralOrPatternQueries(string variable)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            const string literal = "file[1].txt";
            File.WriteAllText(Path.Combine(temp.Path, literal), "literal");
            File.WriteAllText(Path.Combine(temp.Path, "file1.txt"), "match");
            var previous = Environment.GetEnvironmentVariable(variable);
            try
            {
                Environment.SetEnvironmentVariable(variable, "1");
                await repo.StageAsync(literal);
                Assert.Equal(literal, Assert.Single((await repo.RetrieveStatusAsync()).Added).FilePath);
                var first = await repo.CommitAsync("literal");
                await repo.Index.StageByPathSpecAsync("file[1].txt");
                await repo.CommitAsync("pattern");

                Assert.Equal(first.Id, Assert.Single(await repo.Commits.GetFileHistoryAsync(literal)).Id);
                Assert.Equal(new[] { literal }, await repo.Objects.ListTreeAsync("HEAD", literal));
                Assert.Equal("1", Environment.GetEnvironmentVariable(variable));
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable, previous);
            }
        }

        [Fact]
        public async Task InheritedLocations_CannotRedirectDiscoveryOrStaging()
        {
            using var first = new TempDirectory();
            using var second = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(first.Path);
            var other = await TempDirectory.CreateInitializedRepoAsync(second.Path);
            const string file = "item.txt";
            File.WriteAllText(Path.Combine(first.Path, file), "first");
            File.WriteAllText(Path.Combine(second.Path, file), "second");

            var gitDir = Environment.GetEnvironmentVariable("GIT_DIR");
            var workTree = Environment.GetEnvironmentVariable("GIT_WORK_TREE");
            var index = Environment.GetEnvironmentVariable("GIT_INDEX_FILE");
            var otherGitDir = Path.Combine(second.Path, ".git");
            try
            {
                Environment.SetEnvironmentVariable("GIT_DIR", otherGitDir);
                Environment.SetEnvironmentVariable("GIT_WORK_TREE", second.Path);
                Environment.SetEnvironmentVariable("GIT_INDEX_FILE", Path.Combine(otherGitDir, "index"));

                Assert.True(await GitRepository.IsValidAsync(first.Path));
                await repo.StageAsync(file);
                Assert.Equal("first", (await repo.ExecuteRawAsync(new[] { "show", ":" + file })).StandardOutput);
                Assert.Equal(otherGitDir, Environment.GetEnvironmentVariable("GIT_DIR"));
            }
            finally
            {
                Environment.SetEnvironmentVariable("GIT_DIR", gitDir);
                Environment.SetEnvironmentVariable("GIT_WORK_TREE", workTree);
                Environment.SetEnvironmentVariable("GIT_INDEX_FILE", index);
            }

            Assert.Single((await repo.RetrieveStatusAsync()).Added);
            Assert.Empty((await other.RetrieveStatusAsync()).Added);
        }

        [Fact]
        public async Task DirectRequest_CanSelectAnExplicitRepository()
        {
            using var first = new TempDirectory();
            using var second = new TempDirectory();
            await TempDirectory.CreateInitializedRepoAsync(first.Path);
            await TempDirectory.CreateInitializedRepoAsync(second.Path, "other");
            var variables = new Dictionary<string, string?> { ["GIT_DIR"] = Path.Combine(second.Path, ".git") };
            var request = new GitCommandRequest(new[] { "symbolic-ref", "HEAD" }, first.Path, environmentVariables: variables);
            variables.Clear();

            var result = await new CliWrapGitCommandExecutor().ExecuteAsync(request);
            Assert.Equal("refs/heads/other", result.StandardOutput.TrimEnd('\r', '\n'));
        }
    }
}
