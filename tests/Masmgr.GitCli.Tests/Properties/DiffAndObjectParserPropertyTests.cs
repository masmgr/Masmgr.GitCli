using System;
using System.Globalization;
using System.IO;
using System.Text;
using FsCheck;
using FsCheck.Xunit;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;

namespace Masmgr.GitCli.Tests.Properties
{
    public class DiffAndObjectParserPropertyTests
    {
        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void DiffParser_Merge_PreservesAllEntriesAndSumsLineCounts(
            NullDelimitedPath pathA,
            NullDelimitedPath pathB,
            bool samePath,
            NonNegativeInt addedA,
            NonNegativeInt deletedA,
            NonNegativeInt addedB,
            NonNegativeInt deletedB)
        {
            var p1 = "a/" + pathA.Value;
            var p2 = samePath ? p1 : "b/" + pathB.Value;

            var nameStatus = string.Join("\0", new[] { "M", p1, "A", p2, "" });
            var numStat = string.Join("\0", new[]
            {
                $"{addedA.Get.ToString(CultureInfo.InvariantCulture)}\t{deletedA.Get.ToString(CultureInfo.InvariantCulture)}\t{p1}",
                $"{addedB.Get.ToString(CultureInfo.InvariantCulture)}\t{deletedB.Get.ToString(CultureInfo.InvariantCulture)}\t{p2}",
                ""
            });

            var merged = DiffParser.Merge(
                DiffParser.ParseNameStatusZ(nameStatus),
                DiffParser.ParseNumStatZ(numStat));
            var stats = new PatchStats(merged);

            Assert.Equal(2, stats.Files.Count);
            Assert.Equal(p1, stats.Files[0].Path);
            Assert.Equal(p2, stats.Files[1].Path);
            Assert.Equal(addedA.Get, stats.Files[0].LinesAdded);
            Assert.Equal(addedB.Get, stats.Files[1].LinesAdded);
            Assert.Equal(deletedA.Get, stats.Files[0].LinesDeleted);
            Assert.Equal(deletedB.Get, stats.Files[1].LinesDeleted);
            Assert.Equal(addedA.Get + addedB.Get, stats.TotalLinesAdded);
            Assert.Equal(deletedA.Get + deletedB.Get, stats.TotalLinesDeleted);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void TreeParser_PreservesTheEntirePathAfterTheFirstTab(ValidSha1 sha, NullDelimitedPath path)
        {
            var record = $"100644 blob {sha.Value}\t{path.Value}\0";

            var blob = Assert.Single(TreeParser.ParseBlobs(record));

            Assert.Equal(path.Value, blob.Key);
            Assert.Equal(new ObjectId(sha.Value), blob.Value);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void CatFileBatchParser_RoundTripsBinaryPayloadsAndMissingEntries(
            ValidSha1 sha1,
            ValidSha1 sha2,
            byte[] payload1,
            byte[] payload2)
        {
            var data1 = payload1 ?? Array.Empty<byte>();
            var data2 = payload2 ?? Array.Empty<byte>();

            using var ms = new MemoryStream();
            void WriteAscii(string text)
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                ms.Write(bytes, 0, bytes.Length);
            }

            WriteAscii($"{sha1.Value.ToLowerInvariant()} blob {data1.Length.ToString(CultureInfo.InvariantCulture)}\n");
            ms.Write(data1, 0, data1.Length);
            ms.WriteByte((byte)'\n');

            WriteAscii("v1:missing.bin missing\n");

            WriteAscii($"{sha2.Value.ToLowerInvariant()} blob {data2.Length.ToString(CultureInfo.InvariantCulture)}\n");
            ms.Write(data2, 0, data2.Length);
            ms.WriteByte((byte)'\n');

            var keys = new[] { "file1.bin", "missing.bin", "file2.bin" };
            var parsed = CatFileBatchParser.Parse(ms.ToArray(), keys);

            Assert.Equal(3, parsed.Count);
            Assert.Equal(data1, parsed["file1.bin"]);
            Assert.Null(parsed["missing.bin"]);
            Assert.Equal(data2, parsed["file2.bin"]);
        }

        [Property]
        public void CountObjectsParser_RoundTripsStorageStats(
            NonNegativeInt looseCount,
            NonNegativeInt looseSize,
            NonNegativeInt inPack,
            NonNegativeInt packs)
        {
            var output =
                $"count: {looseCount.Get.ToString(CultureInfo.InvariantCulture)}\n" +
                $"size: {looseSize.Get.ToString(CultureInfo.InvariantCulture)}\n" +
                $"in-pack: {inPack.Get.ToString(CultureInfo.InvariantCulture)}\n" +
                $"packs: {packs.Get.ToString(CultureInfo.InvariantCulture)}\n" +
                "size-pack: 100\nprune-packable: 1\ngarbage: 2\nsize-garbage: 3\n";

            var stats = CountObjectsParser.Parse(output);

            Assert.Equal(looseCount.Get, stats.LooseObjectCount);
            Assert.Equal(looseSize.Get, stats.LooseSizeKilobytes);
            Assert.Equal(inPack.Get, stats.PackedObjectCount);
            Assert.Equal(packs.Get, stats.PackCount);
            Assert.Equal(100, stats.PackSizeKilobytes);
            Assert.Equal(1, stats.PrunePackableCount);
            Assert.Equal(2, stats.GarbageCount);
            Assert.Equal(3, stats.GarbageSizeKilobytes);
        }
    }
}
