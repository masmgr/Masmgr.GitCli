using System.IO;
using System.Text;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class ConfigurationTests
    {
        [Fact]
        public async Task SignatureOutput_DoesNotHideCommits()
        {
            using var temp = new TempDirectory();
            var repo = await GitRepository.InitAsync(temp.Path);
            File.WriteAllText(Path.Combine(temp.Path, "file"), "base\n");
            await repo.StageAllAsync();
            var sig = TempDirectory.DefaultSignature;
            var first = await repo.CommitAsync("base", sig, sig);
            var tree = (await repo.ExecuteRawAsync(new[] { "rev-parse", "HEAD^{tree}" })).StandardOutput.Trim();
            const string identity = "User <user@example.com> 1700000000 +0000\n";
            // A synthetic signature exercises Git's verification output without a private key.
            var data = $"tree {tree}\nparent {first.Sha}\nauthor {identity}committer {identity}" +
                "gpgsig -----BEGIN PGP SIGNATURE-----\n fake\n -----END PGP SIGNATURE-----\n\nsigned\n";
            var result = await new CliWrapGitCommandExecutor().ExecuteAsync(new GitCommandRequest(
                new[] { "hash-object", "-w", "-t", "commit", "--stdin" }, temp.Path, data));
            var sha = result.StandardOutput.Trim();
            await repo.ExecuteRawAsync(new[] { "update-ref", "HEAD", sha });
            await repo.Config.SetAsync("log.showSignature", "true");
            Assert.Equal(sha, (await repo.Commits.LookupAsync("HEAD"))!.Sha);
            Assert.Equal(2, (await repo.Commits.QueryByAsync()).Count);
            Assert.Equal(2, (await repo.Commits.QuerySummariesAsync()).Count);
        }

        [Fact]
        public async Task PatchAndBlame_PreserveFileEncodingAndGitMetadata()
        {
            using var temp = new TempDirectory();
            var repo = await GitRepository.InitAsync(temp.Path);
            var path = Path.Combine(temp.Path, "file");
#if NET10_0_OR_GREATER
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif
            var encoding = Encoding.GetEncoding(932);
            File.WriteAllText(Path.Combine(temp.Path, ".gitattributes"), "file diff=review\n");
            await repo.Config.SetAsync("diff.review.textconv", "git hash-object");
            File.WriteAllText(path, "日本語\n", encoding);
            await repo.StageAllAsync();
            var sig = TempDirectory.DefaultSignature;
            await repo.CommitAsync("変更", sig, sig);
            var line = Assert.Single(await repo.BlameAsync("file", new BlameOptions { ContentEncoding = encoding }));
            Assert.Equal("日本語", line.LineContent);
            Assert.Equal("変更", line.Summary);
            await repo.Config.SetAsync("diff.external", "false");
            await repo.Config.SetAsync("diff.noprefix", "true");
            File.WriteAllText(path, "追加\n", encoding);
            var patch = await repo.Diff.ComparePatchAsync(options: new DiffOptions { PatchEncoding = encoding });
            Assert.Contains("diff --git a/file b/file", patch);
            Assert.Contains("-日本語", patch);
            Assert.Contains("+追加", patch);
            var tag = await repo.Tags.AddAnnotatedAsync("v1", "## Changes\n#123 closed", sig);
            Assert.Contains("## Changes\n#123 closed", tag.AnnotationMessage);
        }

        [Fact]
        public async Task ContinueRebase_UsesPreparedMessageWhenEditorFails()
        {
            using var temp = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(temp.Path);
            await repo.Config.SetAsync("core.editor", "false");
            var file = Path.Combine(temp.Path, "file");
            async Task Commit(string text)
            {
                File.WriteAllText(file, text);
                await repo.StageAllAsync();
                await repo.CommitAsync(text);
            }

            await Commit("base");
            await repo.Branches.AddAsync("topic");
            await Commit("main");
            await repo.CheckoutAsync("topic");
            await Commit("topic");
            Assert.True((await repo.RebaseAsync("main")).HasConflicts);
            File.WriteAllText(file, "resolved");
            await repo.StageAllAsync();
            await repo.ContinueRebaseAsync();
            Assert.Equal("topic", (await repo.Commits.LookupAsync("HEAD"))!.MessageShort);
        }

        [Fact]
        public void ExactSpelling_HandlesMissingParentsAndLiteralWildcards()
        {
            using var temp = new TempDirectory();
            Assert.False(RepositoryPaths.HasExactSpelling(Path.Combine(temp.Path, "missing"), "file"));
            if (Path.DirectorySeparatorChar == '/')
            {
                File.WriteAllText(Path.Combine(temp.Path, "abc"), "");
                Assert.False(RepositoryPaths.HasExactSpelling(temp.Path, "a*?"));
                File.WriteAllText(Path.Combine(temp.Path, "a*?"), "");
                Assert.True(RepositoryPaths.HasExactSpelling(temp.Path, "a*?"));
            }
        }

        [Fact]
        public void DirectoryComparisonAndLocks_FollowVolumeCasing()
        {
            using var temp = new TempDirectory();
            var actual = Directory.CreateDirectory(Path.Combine(temp.Path, "Repo")).FullName;
            var alternate = Path.Combine(temp.Path, "repo");
            var insensitive = Directory.Exists(alternate);
            Assert.Equal(insensitive, RepositoryPaths.SameDirectory(actual, alternate));
            Assert.Equal(insensitive, RepositoryPaths.LockIdentity(actual, null) == RepositoryPaths.LockIdentity(alternate, null));
            if (insensitive)
            {
                Assert.Equal("file", RepositoryPaths.RelativeFilePath(actual, Path.Combine(alternate, "file")));
            }
        }

        [Fact]
        public void LockDirectories_HaveSeparateRootsForDifferentUsers()
        {
            var first = RepositoryGate.UserLockDirectory("one");
            var second = RepositoryGate.UserLockDirectory("two");
            Assert.NotEqual(first, second);
            Assert.Equal(Path.GetDirectoryName(first), Path.GetDirectoryName(second));
        }

        [Fact]
        public void FilteredRemote_PreservesBothUrls()
        {
            var remote = Assert.Single(RemoteParser.Parse("origin\tread (fetch) [blob:none]\norigin\twrite (push)\n"));
            Assert.Equal("read", remote.Url);
            Assert.Equal("write", remote.PushUrl);
        }
    }
}
