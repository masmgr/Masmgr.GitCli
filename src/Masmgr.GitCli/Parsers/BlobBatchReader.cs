using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    internal static class BlobBatchReader
    {
        private const int InputBufferSize = 32 * 1024;
        private const int ScratchBufferSize = 8 * 1024;
        private const int MaxHeaderBytes = 96;
#if NET10_0_OR_GREATER
        private static readonly int MaxByteArrayLength = Array.MaxLength;
#else
        private const int MaxByteArrayLength = 0x7FFFFFC7;
#endif

        internal static async Task<bool> ReadAsync(Stream output, List<ObjectId> ids,
            Func<ObjectId, Stream?, CancellationToken, Task> process, CancellationToken token)
        {
            var input = new BatchInput(output, InputBufferSize);
            var scratch = new byte[ScratchBufferSize];
            foreach (var id in ids)
            {
                token.ThrowIfCancellationRequested();
                var header = await input.ReadHeaderAsync(MaxHeaderBytes, token).ConfigureAwait(false);
                if (header == null)
                {
                    // Let the executor classify a non-zero exit before reporting premature EOF.
                    return false;
                }
                if (header == id.Sha + " missing")
                {
                    await process(id, null, token).ConfigureAwait(false);
                    continue;
                }

                if (!BlobHeaderParser.TryParse(header, id, out var size))
                {
                    throw new InvalidDataException("Expected a matching blob ID, type and size.");
                }

                using (var blob = new BlobStream(input, size))
                {
                    await process(id, blob, token).ConfigureAwait(false);
                    await blob.DrainAsync(scratch, token).ConfigureAwait(false);
                }

                await input.ExpectTerminatorAsync(token).ConfigureAwait(false);
            }

            await input.ExpectEndAsync(token).ConfigureAwait(false);
            return true;
        }

        internal static async Task<byte[]?> BufferAsync(Stream? stream, BlobReadBudget budget, CancellationToken token)
        {
            if (stream == null)
            {
                return null;
            }
            budget.Reserve(stream.Length);
            if (stream.Length > MaxByteArrayLength)
            {
                throw new InvalidDataException("Blob exceeds array size. Use ProcessBlobsAsync to stream its content.");
            }
            var bytes = new byte[(int)stream.Length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = await BatchInput.ReadBytesAsync(stream, bytes, offset, bytes.Length - offset, token).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new InvalidDataException("Truncated blob payload.");
                }
                offset += read;
            }
            return bytes;
        }

        internal static Task<bool> ReadPathsAsync(Stream output, IReadOnlyList<TreePath> paths,
            IReadOnlyList<string> specs, Dictionary<string, byte[]?> results, BlobReadBudget budget, CancellationToken token) =>
            ProcessPathsAsync(output, specs, async (index, stream, ct) =>
            {
                results[paths[index].Original] = await BufferAsync(stream, budget, ct).ConfigureAwait(false);
            }, token);

        internal static async Task<bool> ProcessPathsAsync(Stream output, IReadOnlyList<string> specs,
            Func<int, Stream?, CancellationToken, Task> consume, CancellationToken token)
        {
            // A missing or ambiguous response echoes the entire UTF-8 request.
            int limit = MaxHeaderBytes;
            foreach (var spec in specs)
            {
                limit = Math.Max(limit, Encoding.UTF8.GetByteCount(spec) + " ambiguous\r\n".Length);
            }
            var input = new BatchInput(output, Math.Max(InputBufferSize, limit));
            for (int i = 0; i < specs.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var header = await input.ReadHeaderAsync(limit, token).ConfigureAwait(false);
                if (header == null)
                {
                    return false;
                }
                if (!BlobHeaderParser.TryParse(header, expectedId: null, out var size))
                {
                    if (header != specs[i] + " missing" && header != specs[i] + " ambiguous")
                    {
                        throw new InvalidDataException("Expected a blob or a matching missing or ambiguous response.");
                    }
                    await consume(i, null, token).ConfigureAwait(false);
                    continue;
                }

                using var blob = new BlobStream(input, size);
                await consume(i, blob, token).ConfigureAwait(false);
                if (blob.Position != size)
                {
                    throw new InvalidDataException("Incomplete blob read.");
                }
                await input.ExpectTerminatorAsync(token).ConfigureAwait(false);
            }
            await input.ExpectEndAsync(token).ConfigureAwait(false);
            return true;
        }
    }
}
