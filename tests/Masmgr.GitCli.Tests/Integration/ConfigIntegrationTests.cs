using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Models;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class ConfigIntegrationTests
    {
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
        public async Task Config_PreservesTrailingLinesAndRejectsAmbiguousUnset()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

            await repo.Config.SetAsync("example.key", "one\n\n");
            Assert.Equal("one\n\n", await repo.Config.GetAsync("example.key"));
            await repo.ExecuteRawAsync(new[] { "config", "--add", "example.key", "two" });
            await Assert.ThrowsAnyAsync<GitException>(() => repo.Config.UnsetAsync("example.key"));
            Assert.Equal("two", await repo.Config.GetAsync("example.key"));
        }

        [Fact]
        public async Task Config_ListsLocalEntriesAndAllowsUnsetOfMissingKey()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

            await repo.Config.SetAsync("masmgr-gitcli.test", "ok", ConfigurationLevel.Local);
            var localConfigs = await repo.Config.ListAsync(ConfigurationLevel.Local);
            Assert.Contains(localConfigs, c => c.Key == "masmgr-gitcli.test" && c.Value == "ok");
            await repo.Config.UnsetAsync("masmgr-gitcli.never-existed", ConfigurationLevel.Local);
        }

        [Fact]
        public async Task LocalConfig_RoundTripsValuesAndRemovesKeys()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

            await repo.Config.SetAsync("custom.key", "custom-value", ConfigurationLevel.Local);
            Assert.Equal("custom-value", await repo.Config.GetAsync("custom.key", ConfigurationLevel.Local));
            await repo.Config.UnsetAsync("custom.key", ConfigurationLevel.Local);
            Assert.Null(await repo.Config.GetAsync("custom.key", ConfigurationLevel.Local));
        }
    }
}
