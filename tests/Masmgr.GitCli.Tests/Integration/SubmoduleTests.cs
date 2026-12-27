using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class SubmoduleTests
    {
        [Theory]
        [InlineData("\u3000module\u3000")]
        [InlineData("lib (copy)")]
        public async Task List_UninitializedSubmodulePreservesEntirePath(string path)
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var commit = await repo.CommitAsync("initial", options: new CommitOptions { AllowEmptyCommit = true });

            // A gitlink and a path mapping are enough for status, without a clone or network access.
            await repo.ExecuteRawAsync(new[] { "config", "--file", ".gitmodules", "submodule.lib.path", path });
            await repo.ExecuteRawAsync(new[] { "update-index", "--add", "--cacheinfo", "160000", commit.Sha, path });

            var module = Assert.Single(await repo.Submodules.ListAsync());
            Assert.Equal(SubmoduleStatus.Uninitialized, module.Status);
            Assert.Equal(path, module.Path);
            Assert.Null(module.Describe);
        }
    }
}
