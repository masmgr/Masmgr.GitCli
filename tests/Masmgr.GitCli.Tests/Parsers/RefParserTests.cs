using System.Linq;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;
using static Masmgr.GitCli.Tests.Parsers.ParserTestIds;

namespace Masmgr.GitCli.Tests.Parsers
{
    public class RefParserTests
    {
        [Theory]
        [InlineData("refs/heads/topic", "", "topic")]
        [InlineData("refs/remotes/origin/main", "\t", "origin/main")]
        [InlineData("refs/custom/other", "\t\t", "fallback")]
        public void Branches_PreferCanonicalNamesAndAllowMissingTrackingFields(string canonical, string suffix, string expected)
        {
            var branch = Assert.Single(RefParser.ParseBranches($"{canonical}\tfallback\t{Sha1A}\t*{suffix}"));
            Assert.Equal(expected, branch.FriendlyName);
            Assert.Null(branch.TrackedBranchName);
            Assert.Null(branch.AheadBy);
            Assert.Null(branch.BehindBy);
        }

        [Theory]
        [InlineData("Alice", "")]
        [InlineData("", "alice@example.com")]
        public void AnnotatedTag_UsesOwnIdWithoutPeeledTargetAndKeepsPartialTagger(string name, string email)
        {
            var record = $"refs/tags/v1\0tags/v1\0tag\0{Sha1A}\0\0{name}\0<{email}>\0\0message\0";
            var tag = Assert.Single(RefParser.ParseTagWire(record));
            Assert.Equal("v1", tag.FriendlyName);
            Assert.Equal(Sha1A, tag.TagObjectId!.Sha);
            Assert.Equal(tag.TagObjectId, tag.TargetId);
            Assert.Equal(name, tag.Tagger!.Name);
            Assert.Equal(email, tag.Tagger.Email);
        }

        [Theory]
        [InlineData("tag")]
        [InlineData("commit")]
        public void TagWire_SkipsInvalidObjectIdsAndContinues(string type)
        {
            var invalid = $"refs/tags/bad\0bad\0{type}\0invalid\0{Sha1A}\0\0\0\0message\0";
            var valid = $"refs/tags/good\0good\0commit\0{Sha1B}\0\0\0\0\0\0";
            var tag = Assert.Single(RefParser.ParseTagWire(invalid + "\n" + valid));
            Assert.Equal(Sha1B, tag.TargetId.Sha);
            Assert.Null(tag.TagObjectId);
        }

        [Fact]
        public void RemoteReferences_KeepDistinctNamesEndingInUnicodeSpace()
        {
            var refs = RemoteParser.ParseReferences($"{Sha1A}\trefs/heads/main\r\n{Sha1B}\trefs/heads/main\u3000\r\n");
            Assert.Equal(Sha1A, refs["refs/heads/main"].Sha);
            Assert.Equal(Sha1B, refs["refs/heads/main\u3000"].Sha);
        }

        [Fact]
        public void TagWire_PreservesMessageAndIgnoresIncompleteRecord()
        {
            const string message = "before\u001fmiddle\u001eafter";
            var record = $"refs/tags/v1\0v1\0tag\0{Sha1A}\0{Sha1B}\0\0\0\0{message}\n\0";
            var tag = Assert.Single(RefParser.ParseTagWire(record + "\r\nrefs/tags/partial\0"));
            Assert.Equal(message, tag.AnnotationMessage);
            Assert.Equal(Sha1B, tag.TargetId.Sha);
        }

        [Fact]
        public void BranchWire_UsesTheSymbolicTargetInsteadOfTheNameSuffix()
        {
            var output = $"refs/remotes/origin/HEAD\torigin/HEAD\t{Sha1A}\t \t\t\trefs/remotes/origin/main\n" +
                         $"refs/remotes/origin/release/HEAD\torigin/release/HEAD\t{Sha1B}\t \t\t\t\n";

            var direct = Assert.Single(RefParser.ParseBranches(output));

            Assert.Equal("origin/release/HEAD", direct.FriendlyName);
            Assert.Equal(Sha1B, direct.TipId!.Sha);
        }

        [Fact]
        public void RefParser_ParsesBranchesAndSkipsRemoteHead()
        {
            var output = string.Join("\n", new[]
            {
                $"refs/heads/main\tmain\t{Sha1A}\t*\torigin/main\tahead 3, behind 2",
                $"refs/heads/feature/test\tfeature/test\t{Sha1B}\t \t\t",
                $"refs/remotes/origin/HEAD\torigin/HEAD\t{Sha1A}\t \t\t",
                $"refs/remotes/origin/main\torigin/main\t{Sha1A}\t \t\t"
            });

            var branches = RefParser.ParseBranches(output);

            Assert.Equal(3, branches.Count);
            var main = branches.Single(b => b.FriendlyName == "main");
            Assert.True(main.IsCurrentRepositoryHead);
            Assert.False(main.IsRemote);
            Assert.Equal("origin/main", main.TrackedBranchName);
            Assert.Equal(3, main.AheadBy);
            Assert.Equal(2, main.BehindBy);

            var remoteMain = branches.Single(b => b.FriendlyName == "origin/main");
            Assert.True(remoteMain.IsRemote);
        }

        [Fact]
        public void RefParser_ParsesLightweightAndAnnotatedTags()
        {
            var lightweight = string.Join("\x1f", new[]
            {
                "refs/tags/v1.0.0", "v1.0.0", "commit", Sha1A, "", "", "", "", ""
            });
            var annotated = string.Join("\x1f", new[]
            {
                "refs/tags/v2.0.0", "v2.0.0", "tag", Sha1B, Sha1A,
                "Release Bot", "<bot@example.com>", "2026-05-01T12:00:00+00:00",
                "Release 2.0.0\n\nNotes here\n"
            });

            var tags = RefParser.ParseTags(lightweight + "\x1e\n" + annotated + "\x1e");

            Assert.Equal(2, tags.Count);

            var t1 = tags.Single(t => t.FriendlyName == "v1.0.0");
            Assert.False(t1.IsAnnotated);
            Assert.Equal(new ObjectId(Sha1A), t1.TargetId);

            var t2 = tags.Single(t => t.FriendlyName == "v2.0.0");
            Assert.True(t2.IsAnnotated);
            Assert.Equal(new ObjectId(Sha1A), t2.TargetId);
            Assert.Equal(new ObjectId(Sha1B), t2.TagObjectId);
            Assert.Equal("Release Bot", t2.Tagger?.Name);
            Assert.Equal("bot@example.com", t2.Tagger?.Email);
            Assert.Contains("Release 2.0.0", t2.AnnotationMessage);
        }

        [Fact]
        public void RemoteParser_SelectsExactBranchAndPreservesEmptyTrackingFields()
        {
            const string output = "refs/heads/main\torigin\trefs/heads/shared\nrefs/heads/new\t\t\n";
            Assert.Equal(("refs/heads/main", "origin", "refs/heads/shared"), RemoteParser.ParseTrackingTarget(output, null));
            Assert.Equal(("refs/heads/new", "", ""), RemoteParser.ParseTrackingTarget(output, "refs/heads/new"));
            Assert.Null(RemoteParser.ParseTrackingTarget(output, "refs/heads/absent"));

            var refs = RemoteParser.ParseReferences($"invalid\tbad\n{Sha1A}\trefs/heads/main\n");
            var item = Assert.Single(refs);
            Assert.Equal("refs/heads/main", item.Key);
            Assert.Equal(Sha1A, item.Value.Sha);
        }

        [Fact]
        public void RemoteParser_PreservesOrderAndCombinesPushBeforeFilteredFetch()
        {
            const string output = "origin\tgit@example.com:repo.git (push)\r\n" +
                "mirror\thttps://example.com/mirror (fetch)\r\n" +
                "origin\thttps://example.com/repo (fetch) [blob:none]\r\n";
            var remotes = RemoteParser.Parse(output);

            Assert.Equal(new[] { "origin", "mirror" }, remotes.Select(remote => remote.Name));
            Assert.Equal("https://example.com/repo", remotes[0].Url);
            Assert.Equal("git@example.com:repo.git", remotes[0].PushUrl);
            Assert.Equal("https://example.com/mirror", remotes[1].Url);
            Assert.Equal(remotes[1].Url, remotes[1].PushUrl);
        }

        [Fact]
        public void RemoteParser_UsesPushOnlyUrlAndSkipsMissingNames()
        {
            var remote = Assert.Single(RemoteParser.Parse(
                "\thttps://example.com/invalid (fetch)\ninvalid\npublish\tgit@example.com:repo.git (push)\n"));
            Assert.Equal("publish", remote.Name);
            Assert.Equal("git@example.com:repo.git", remote.Url);
            Assert.Equal(remote.Url, remote.PushUrl);
        }

        [Fact]
        public void RemoteParser_OnlyStripsTrailingFetchFilter()
        {
            const string url = "file:///path (fetch) [archive]/repo";
            var remote = Assert.Single(RemoteParser.Parse($"origin\t{url} (fetch) [tree:0]\n"));
            Assert.Equal(url, remote.Url);
            Assert.Equal(url, remote.PushUrl);
        }

        [Fact]
        public void RemoteParser_SeparatesFetchAndPushUrls()
        {
            var remoteOut = "origin\thttps://example.com/repo.git (fetch)\norigin\tgit@example.com:repo.git (push)\n";
            var remotes = RemoteParser.Parse(remoteOut);
            Assert.Single(remotes);
            Assert.Equal("origin", remotes[0].Name);
            Assert.Equal("https://example.com/repo.git", remotes[0].Url);
            Assert.Equal("git@example.com:repo.git", remotes[0].PushUrl);
        }
    }
}
