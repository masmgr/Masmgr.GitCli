using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GitWrapper.Execution;
using Xunit;

namespace GitWrapper.Tests.Integration
{
    // Environment variables are shared by every test running in the same process.
    [CollectionDefinition(nameof(RepositoryEnvironmentTests), DisableParallelization = true)]
    public class RepositoryEnvironmentTestGroup { }

    [Collection(nameof(RepositoryEnvironmentTests))]
    public class RepositoryEnvironmentTests
    {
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
