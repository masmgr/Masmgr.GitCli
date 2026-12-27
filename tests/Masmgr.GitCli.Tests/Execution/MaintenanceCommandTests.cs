using System;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class MaintenanceCommandTests
    {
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
        public async Task Gc_CombinesAutoAggressiveAndPruneExpiry()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Maintenance.GcAsync(new GcOptions { Auto = true, Aggressive = true, PruneExpire = "now" });
            Assert.Equal(new[] { "gc", "--auto", "--aggressive", "--prune=now" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task Gc_DisablesPruning()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Maintenance.GcAsync(new GcOptions { NoPrune = true });
            Assert.Equal(new[] { "gc", "--no-prune" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task Prune_PassesDryRunAndExpiry()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Maintenance.PruneAsync(new PruneOptions { DryRun = true, Expire = "2.weeks.ago" });
            Assert.Equal(new[] { "prune", "--dry-run", "--expire=2.weeks.ago" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task Repack_UsesGeometricInsteadOfAllAndWritesBitmap()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Maintenance.RepackAsync(new RepackOptions
            {
                All = true,
                DeleteRedundantPacks = true,
                WriteBitmapIndex = true,
                Geometric = true
            });
            Assert.Equal(new[] { "repack", "-d", "--write-bitmap-index", "--geometric=2" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task Fsck_PassesIntegrityAndReportingOptions()
        {
            var recorder = new RecordingGitCommandExecutor();
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            await repo.Maintenance.FsckAsync(new FsckOptions
            {
                Full = true,
                Strict = true,
                ConnectivityOnly = true,
                NoDangling = true
            });
            Assert.Equal(new[] { "fsck", "--full", "--strict", "--connectivity-only", "--no-dangling" }, Assert.Single(recorder.Requests).Arguments);
        }

        [Fact]
        public async Task Clean_PassesPathSpecAndParsesRemovedPaths()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: new string('a', 40));
            using var temp = new Integration.TempDirectory();
            var repo = recorder.CreateRepository(temp.Path);

            recorder.CommandResults["clean"] = new GitCommandResult(0, "Would remove out/temp.log\u3000\n", "", TimeSpan.Zero);
            var cleaned = await repo.Maintenance.CleanAsync(new CleanOptions { IncludeDirectories = true, OnlyIgnored = true, DryRun = true, PathSpec = new[] { "out/" } });
            Assert.Equal(new[] { "clean", "-n", "-d", "-X", "--", "out/" }, Assert.Single(recorder.Requests).Arguments);
            Assert.Equal(new[] { "out/temp.log\u3000" }, cleaned);
        }

        [Fact]
        public async Task Maintenance_ProbesVersionAndBuildsAutoAndIndexRequests()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(stdout: "git version 2.56.1.windows.1");
            var repo = recorder.CreateRepository(temp.Path);

            Assert.Equal(new Version(2, 56, 1), await repo.Maintenance.GetGitVersionAsync());
            await repo.Maintenance.RunAutoAsync();
            await repo.Maintenance.WriteMultiPackIndexAsync();
            Assert.Equal(new[] { "--version" }, recorder.SingleRequest("--version").Arguments);
            Assert.Equal(new[] { "maintenance", "run", "--auto" }, recorder.SingleRequest("maintenance").Arguments);
            Assert.Equal(new[] { "multi-pack-index", "write" }, recorder.SingleRequest("multi-pack-index").Arguments);
        }
    }
}
