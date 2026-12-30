using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FsCheck;
using FsCheck.Xunit;
using Masmgr.GitCli.Parsers;
using Masmgr.GitCli.Tests.Parsers;
using Xunit;

namespace Masmgr.GitCli.Tests.Properties
{
    public class ParserPropertyTests
    {
        private static void AssertLogFraming<T>(string input, int fieldCount, Func<string, IReadOnlyList<T>> parse)
        {
            int terminators = input.Count(c => c == '\0');
            if (input.Length > 0 && (input[input.Length - 1] != '\0' || terminators % fieldCount != 0))
            {
                Assert.Throws<InvalidDataException>(() => parse(input));
                return;
            }

            AssertValidOrMalformed(() => parse(input));
        }

        private static void AssertValidOrMalformed(Action parse)
        {
            var error = Record.Exception(parse);
            if (error != null)
            {
                Assert.IsType<InvalidDataException>(error);
            }
        }

        [Property]
        public void AllParsers_NeverCrashOnArbitraryStrings(NonNull<string> arbitraryInput)
        {
            var input = arbitraryInput.Get;

            if (Models.ObjectId.TryParse(input, out var id))
            {
                Assert.Equal(id, ParserPrimitives.ParseObjectId(input));
            }
            else
            {
                Assert.Throws<InvalidDataException>(() => ParserPrimitives.ParseObjectId(input));
            }

            Assert.NotNull(StatusPorcelainV2Parser.Parse(input));
            Assert.NotNull(LogParser.Parse(input));
            var expected = new Models.ObjectId(ParserTestIds.Sha1A);
            AssertValidOrMalformed(() => Assert.Equal(expected, LogParser.ParseSingle(input, expected).Id));
            AssertValidOrMalformed(() => Assert.NotNull(RepositoryInfoParser.ParseDereferencedHead(input)));
            _ = RevisionRangeParser.IsExpansion("a..b", input);
            _ = RevisionRangeParser.IsExpansion("a...b", input);
            AssertLogFraming(input, 10, LogParser.ParseWire);
            AssertLogFraming(input, 4, LogParser.ParseSummaries);
            Assert.NotNull(TreeParser.ParseBlobs(input));
            Assert.NotNull(DiffParser.ParseRawZ(input));
            _ = Operations.GitVersionCommand.ParseVersion(input);
            Assert.NotNull(RefParser.ParseBranches(input));
            Assert.NotNull(RefParser.ParseTags(input));
            Assert.NotNull(RefParser.ParseTagWire(input));
            Assert.NotNull(DiffParser.ParseNameStatusZ(input));
            Assert.NotNull(DiffParser.ParseNumStatZ(input));
            Assert.NotNull(StashParser.Parse(input));
            Assert.NotNull(ConfigParser.ParseNullDelimited(input));
            Assert.NotNull(RemoteParser.Parse(input));
            Assert.NotNull(RemoteParser.ParseReferences(input));
            _ = RemoteParser.ParseTrackingTarget(input, null);
            Assert.NotNull(CountObjectsParser.Parse(input));
            Assert.NotNull(CleanParser.Parse(input));
            _ = RepositoryLocationParser.Parse(input);
            _ = RepositoryInfoParser.Parse(input, headOmitted: false);
            _ = RepositoryInfoParser.Parse(input, headOmitted: true);
            _ = RepositoryInfoParser.ParseSymbolicHead(input);
            _ = RepositoryLocationParser.ParsePath(input);
            _ = BlobHeaderParser.TryParse(input, null, out _);
            Assert.NotNull(CatFileBatchParser.Parse(Encoding.UTF8.GetBytes(input), new[] { "a.txt", "b.txt" }));
            Assert.NotNull(BlameParser.Parse(input));
            Assert.NotNull(SubmoduleParser.Parse(input));
            Assert.NotNull(WorktreeParser.Parse(input));
            _ = GitProgressParser.TryParse(input, out _);
        }
    }
}
