using System;
using System.IO;
using System.Threading.Tasks;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class MaintenanceIntegrationTests
    {
        [Fact]
        public async Task Maintenance_WritesMultiPackIndexAfterRepack()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("first", options: new CommitOptions { AllowEmptyCommit = true });

            if (repo.Maintenance.GetGitVersion() >= new Version(2, 30))
            {
                repo.Maintenance.RunAuto();
            }
            repo.Maintenance.Repack();
            repo.Maintenance.WriteMultiPackIndex();
            Assert.True(repo.Maintenance.CountObjects().PackCount > 0);
            Assert.True(File.Exists(Path.Combine(temp.Path, ".git", "objects", "pack", "multi-pack-index")));
        }

        [Fact]
        public async Task Maintenance_CountObjectsGcRepackPruneFsckAndCommitGraph()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var sig = TempDirectory.DefaultSignature;

            File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "hello\n");
            await repo.StageAllAsync();
            await repo.CommitAsync("C1", sig, sig);

            var beforeGc = await repo.Maintenance.CountObjectsAsync();
            Assert.True(beforeGc.LooseObjectCount > 0);

            // Run GC to pack loose objects
            await repo.Maintenance.GcAsync(new GcOptions { PruneExpire = "now" });
            var afterGc = await repo.Maintenance.CountObjectsAsync();
            Assert.True(afterGc.PackCount >= 1);
            Assert.True(afterGc.PackedObjectCount > 0);

            // Repack, Prune (dry-run), Fsck, WriteCommitGraph
            await repo.Maintenance.RepackAsync(new RepackOptions { All = true, DeleteRedundantPacks = true });
            await repo.Maintenance.PruneAsync(new PruneOptions { DryRun = true });

            var fsck = await repo.Maintenance.FsckAsync(new FsckOptions { Full = true });
            Assert.True(fsck.IsHealthy);

            await repo.Maintenance.WriteCommitGraphAsync();
            Assert.True(File.Exists(Path.Combine(temp.Path, ".git", "objects", "info", "commit-graph")));
        }

        [Fact]
        public async Task GeometricRepack_SucceedsWithLooseObjects()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);

            File.WriteAllText(Path.Combine(temp.Path, "file"), "content");
            await repo.StageAllAsync();
            await repo.CommitAsync("initial", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);

            await repo.Maintenance.RepackAsync(new RepackOptions { Geometric = true });
        }

        [Fact]
        public async Task Clean_PreviewAndRemovalDistinguishUnicodeWhitespace()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var names = new[] { "foo", "\u3000foo", "foo\u3000" };
            foreach (var name in names)
            {
                File.WriteAllText(Path.Combine(temp.Path, name), "untracked");
            }

            var preview = await repo.Maintenance.CleanAsync(new CleanOptions { DryRun = true });
            Assert.Equal(names.Length, preview.Count);
            Assert.All(names, name => Assert.Contains(name, preview));
            var removed = await repo.Maintenance.CleanAsync(new CleanOptions { PathSpec = new[] { "foo\u3000" } });
            Assert.Equal("foo\u3000", Assert.Single(removed));
            Assert.False(File.Exists(Path.Combine(temp.Path, "foo\u3000")));
            Assert.True(File.Exists(Path.Combine(temp.Path, "foo")));
            Assert.True(File.Exists(Path.Combine(temp.Path, "\u3000foo")));
        }

        [Fact]
        public async Task Clean_EmptySelectionPreservesUntrackedFiles()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            var file = Path.Combine(temp.Path, "keep.txt");
            File.WriteAllText(file, "untracked");

            var options = new CleanOptions { PathSpec = Array.Empty<string>() };
            Assert.Empty(await repo.Maintenance.CleanAsync(options));
            Assert.Equal("untracked", File.ReadAllText(file));
            Assert.Contains("keep.txt", await repo.Maintenance.CleanAsync(new CleanOptions { DryRun = true }));
        }

        [Fact]
        public async Task Clean_DryRunLeavesUntrackedFilesAndDirectoriesIntact()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });

            var junkDir = Path.Combine(temp.Path, "junkdir");
            Directory.CreateDirectory(junkDir);
            File.WriteAllText(Path.Combine(junkDir, "tmp.txt"), "junk");
            File.WriteAllText(Path.Combine(temp.Path, "untracked.tmp"), "junk");

            var dryClean = await repo.Maintenance.CleanAsync(new CleanOptions { DryRun = true, IncludeDirectories = true });
            Assert.NotEmpty(dryClean);
            Assert.True(File.Exists(Path.Combine(temp.Path, "untracked.tmp")));

            var realClean = await repo.Maintenance.CleanAsync(new CleanOptions { IncludeDirectories = true });
            Assert.NotEmpty(realClean);
            Assert.False(File.Exists(Path.Combine(temp.Path, "untracked.tmp")));
            Assert.False(Directory.Exists(junkDir));
        }
    }
}
