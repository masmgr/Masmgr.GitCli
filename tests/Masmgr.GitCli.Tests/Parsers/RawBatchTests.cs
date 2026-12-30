using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;
using Xunit;

namespace Masmgr.GitCli.Tests.Parsers
{
    public class RawBatchTests
    {
        [Theory]
        [InlineData(40)]
        [InlineData(64)]
        public void TreeListing_PreservesLiteralPathsAndSkipsNonBlobs(int width)
        {
            var id = new string('a', width);
            var tree = TreeParser.ParseBlobs($"100644 blob {id}\ta\tb\nfile\0" +
                $"040000 tree {id}\tdir\0bad\0" + $"100644 blob {id}\ttruncated");
            Assert.Equal(id, Assert.Single(tree).Value.Sha);
            Assert.Contains("a\tb\nfile", tree.Keys);
        }

        [Fact]
        public async Task PathBatch_HeaderAcrossBufferBoundaryPreservesBinaryDataAndLongMissingSpec()
        {
            var id = new string('b', 40);
            var data = new byte[32700];
            new Random(123).NextBytes(data);
            var missing = "HEAD:" + new string('界', 120);
            using var bytes = new MemoryStream();
            void Append(string text)
            {
                var encoded = Encoding.UTF8.GetBytes(text);
                bytes.Write(encoded, 0, encoded.Length);
            }
            Append($"{id} blob {data.Length}\n");
            bytes.Write(data, 0, data.Length);
            Append($"\n{missing} missing\n{id} blob 0\n\n");
            bytes.Position = 0;
            var results = new Dictionary<string, byte[]?>();
            Assert.True(await BlobBatchReader.ReadPathsAsync(bytes, Paths("a", "b", "c"),
                new[] { "HEAD:a", missing, "HEAD:c" }, results, new Internal.BlobReadBudget(null, null), default));
            Assert.Equal(data, results["a"]);
            Assert.Null(results["b"]);
            Assert.Empty(results["c"]!);
        }

        [Fact]
        public async Task FragmentedPayload_PreservesBomAndBoundsAsyncReadRequests()
        {
            var data = new string('x', 150000) + "終";
            var encoding = Encoding.UTF32;
            var payload = encoding.GetBytes(data);
            var bom = encoding.GetPreamble();
            var header = Encoding.ASCII.GetBytes(new string('a', 40) + $" blob {payload.Length + bom.Length}\n");
            using var input = new FragmentedInput(header.Length + 1);
            input.Write(header, 0, header.Length);
            input.Write(bom, 0, bom.Length);
            input.Write(payload, 0, payload.Length);
            input.WriteByte((byte)'\n');
            input.Position = 0;
            Assert.True(await BlobBatchReader.ProcessPathsAsync(input, new[] { "HEAD:file" }, async (_, stream, token) =>
            {
                using var reader = new StreamReader(stream!, Encoding.UTF8, true, 8192, true);
#if NET10_0_OR_GREATER
                Assert.Equal(data, await reader.ReadToEndAsync(token));
#else
                Assert.Equal(data, await reader.ReadToEndAsync());
#endif
            }, default));
            input.Position = 0;
            var results = new Dictionary<string, byte[]?>();
            Assert.True(await BlobBatchReader.ReadPathsAsync(input, Paths("file"), new[] { "HEAD:file" },
                results, new Internal.BlobReadBudget(null, null), default));
            Assert.Equal(payload.Length + bom.Length, results["file"]!.Length);
            Assert.InRange(input.LargestRequest, 1, 64 * 1024);
        }

        [Fact]
        public async Task PathBatch_PreservesBinaryContentAtEverySplitPoint()
        {
            var id = new string('a', 40);
            var payload = new byte[] { 0, 10, 13, 255, 0 };
            var header = Encoding.ASCII.GetBytes($"{id} blob {payload.Length}\n");
            var rest = Encoding.UTF8.GetBytes("\nHEAD:欠損 missing\n");
            for (var split = 1; split < header.Length + payload.Length + rest.Length; split++)
            {
                using var input = new FragmentedInput(split);
                input.Write(header, 0, header.Length);
                input.Write(payload, 0, payload.Length);
                input.Write(rest, 0, rest.Length);
                input.Position = 0;

                var results = new Dictionary<string, byte[]?>();
                await BlobBatchReader.ReadPathsAsync(input, Paths("a", "欠損"), new[] { "HEAD:a", "HEAD:欠損" },
                    results, new Internal.BlobReadBudget(null, null), default);

                Assert.Equal(payload, results["a"]);
                Assert.Null(results["欠損"]);
            }
        }

        private sealed class FragmentedInput(int firstRead) : MemoryStream
        {
            internal int LargestRequest { get; private set; }

            private int Limit(int count)
            {
                LargestRequest = Math.Max(LargestRequest, count);
                return Math.Min(count, Position == 0 ? firstRead : 8192);
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                base.ReadAsync(buffer, offset, Limit(count), cancellationToken);

#if NET10_0_OR_GREATER
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
                base.ReadAsync(buffer.Slice(0, Limit(buffer.Length)), cancellationToken);
#endif
        }

        [Theory]
        [InlineData(40, 0L)]
        [InlineData(64, 2147483648L)]
        [InlineData(64, long.MaxValue)]
        public void BlobHeader_PreservesLongLengthAndChecksRequestedId(int width, long size)
        {
            var id = new ObjectId(new string('b', width));
            var other = new ObjectId(new string('a', width));
            var header = $"{id.Sha} blob {size}";

            Assert.True(BlobHeaderParser.TryParse(header, id, out var byId));
            Assert.True(BlobHeaderParser.TryParse(header, null, out var byPath));
            Assert.Equal(size, byId);
            Assert.Equal(size, byPath);
            Assert.False(BlobHeaderParser.TryParse(header, other, out _));
        }

        [Fact]
        public void PublicBatchParser_StillAcceptsNonBlobPayloads()
        {
            var header = new string('a', 40) + " tree 1\nx\n";
            var result = CatFileBatchParser.Parse(Encoding.ASCII.GetBytes(header), new[] { "tree" });
            Assert.Equal(new byte[] { (byte)'x' }, result["tree"]);
        }

        [Theory]
        [InlineData("2147483648", 1024L, "MaxBlobSizeBytes")]
        [InlineData("2147483648", null, "array size")]
        [InlineData("2147483592", null, "array size")]
        public async Task PathBatch_ChecksLargeSizesBeforeReadingPayload(string size, long? limit, string expected)
        {
            var header = new string('c', 64) + " blob " + size + "\n";
            using var input = new MemoryStream(Encoding.ASCII.GetBytes(header));
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => BlobBatchReader.ReadPathsAsync(input,
                Paths("a"), new[] { "HEAD:a" }, new Dictionary<string, byte[]?>(),
                new Internal.BlobReadBudget(limit, null), default));
            Assert.Contains(expected, error.Message);
        }

        [Fact]
        public async Task PathBatch_RejectsOversizedHeaderBeforeReadingPayload()
        {
            var header = new string('c', 40) + " blob 1000000000\n";
            using var input = new MemoryStream(Encoding.ASCII.GetBytes(header));
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => BlobBatchReader.ReadPathsAsync(input,
                Paths("a"), new[] { "HEAD:a" }, new Dictionary<string, byte[]?>(),
                new Internal.BlobReadBudget(1024, null), default));
            Assert.Contains("MaxBlobSizeBytes", error.Message);
        }

        [Fact]
        public async Task PathBatch_RejectsUnrelatedMissingResponse()
        {
            using var input = new MemoryStream(Encoding.ASCII.GetBytes("HEAD:b missing\n"));
            await Assert.ThrowsAsync<InvalidDataException>(() => BlobBatchReader.ReadPathsAsync(input,
                Paths("a"), new[] { "HEAD:a" }, new Dictionary<string, byte[]?>(),
                new Internal.BlobReadBudget(null, null), default));
        }

        [Theory]
        [InlineData(40)]
        [InlineData(64)]
        public void RawDiffAndSummary_PreserveFields(int width)
        {
            var sha = new string('a', width);
            var zero = new string('0', width);
            var changes = DiffParser.ParseRawZ($":100644 100644 {sha} {sha} R095\0a\nb\0c\td\0:100644 000000 {sha} {zero} D\0gone\0");
            Assert.Equal("a\nb", changes[0].OldPath);
            Assert.Equal("c\td", changes[0].Path);
            Assert.Equal(95, changes[0].SimilarityPercentage);
            Assert.Equal(sha, changes[0].NewObjectId!.Sha);
            Assert.Null(changes[1].NewObjectId);
            Assert.Equal(sha, changes[1].OldObjectId!.Sha);
            var summary = Assert.Single(LogParser.ParseSummaries($"{sha}\0\0Author\02024-01-01T12:00:00+09:00\0"));
            Assert.Empty(summary.Subject);
            Assert.Equal(TimeSpan.FromHours(9), summary.AuthorDate.Offset);
        }

        [Theory]
        [InlineData(" blob 3\nab")]
        [InlineData(" blob 1\naX")]
        [InlineData(" blob 1\na\nextra")]
        [InlineData(" tree 0\n\n")]
        [InlineData(" blob extra 1\nx\n")]
        [InlineData(" blob +1\nx\n")]
        [InlineData(" blob  1\nx\n")]
        [InlineData(" blob 1 \nx\n")]
        [InlineData(" blob 9223372036854775808\n")]
        [InlineData("0 missing\n")]
        public async Task InvalidBatch_Throws(string suffix)
        {
            var id = new ObjectId(new string('b', 40));
            using var bytes = new MemoryStream(Encoding.ASCII.GetBytes(id.Sha + suffix));
            await Assert.ThrowsAsync<InvalidDataException>(() => BlobBatchReader.ReadAsync(bytes,
                new List<ObjectId> { id }, (_, _, _) => Task.CompletedTask, default));

            bytes.Position = 0;
            await Assert.ThrowsAsync<InvalidDataException>(() => BlobBatchReader.ReadPathsAsync(bytes,
                Paths("a"), new[] { "HEAD:a" }, new Dictionary<string, byte[]?>(),
                new Internal.BlobReadBudget(null, null), default));
        }

        private static Internal.TreePath[] Paths(params string[] paths) =>
            Array.ConvertAll(paths, path => new Internal.TreePath(path, nameof(paths)));
    }
}
