using System;
using System.IO;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;

namespace Masmgr.GitCli.Tests.Parsers
{
    public class ObjectIdTests
    {
        [Fact]
        public void ObjectId_NormalizesSha1AndRejectsMalformedIds()
        {
            var sha1 = new ObjectId("ABCDEF0123456789ABCDEF0123456789ABCDEF01");
            Assert.Equal("abcdef0123456789abcdef0123456789abcdef01", sha1.Sha);
            Assert.Equal("abcdef0", sha1.ShortSha);

            Assert.Throws<ArgumentException>(() => new ObjectId("not-a-valid-sha"));
            Assert.False(ObjectId.TryParse("12345", out _));
        }

        [Theory]
        [InlineData(40)]
        [InlineData(64)]
        public void ParseObjectId_RequiresOneValidGitId(int length)
        {
            var sha = new string('A', length);

            Assert.Equal(new string('a', length), ParserPrimitives.ParseObjectId(sha + "\n").Sha);
            Assert.Throws<InvalidDataException>(() => ParserPrimitives.ParseObjectId(sha + "\n" + sha));
            Assert.Throws<InvalidDataException>(() => ParserPrimitives.ParseObjectId(new string('g', length)));
        }

        [Fact]
        public void ObjectId_AcceptsSha256()
        {
            var sha = new string('A', 64);
            Assert.True(ObjectId.TryParse(sha, out var id));
            Assert.Equal(new string('a', 64), id!.Sha);
        }
    }
}
