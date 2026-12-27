using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    internal static class BlobBatchReader
    {
        private const int InputBufferSize = 32 * 1024;
        private const int ScratchBufferSize = 8 * 1024;
        private const int MaxHeaderBytes = 96;

        internal static async Task<bool> ReadAsync(Stream output, List<ObjectId> ids,
            Func<ObjectId, Stream?, CancellationToken, Task> process, CancellationToken token)
        {
            using var input = new BufferedStream(output, InputBufferSize);
            var scratch = new byte[ScratchBufferSize];
            foreach (var id in ids)
            {
                token.ThrowIfCancellationRequested();
                var header = await ReadHeaderAsync(input, scratch, token).ConfigureAwait(false);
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

                var prefix = id.Sha + " blob ";
                if (!header.StartsWith(prefix, StringComparison.Ordinal) ||
                    !long.TryParse(header.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var size))
                {
                    throw new InvalidDataException("Expected a matching blob ID, type and size.");
                }

                using (var blob = new BlobStream(input, size))
                {
                    await process(id, blob, token).ConfigureAwait(false);
                    await blob.DrainAsync(scratch, token).ConfigureAwait(false);
                }

                if (await ReadBytesAsync(input, scratch, 0, 1, token).ConfigureAwait(false) != 1 || scratch[0] != '\n')
                {
                    throw new InvalidDataException("Missing blob terminator.");
                }
            }

            if (await ReadBytesAsync(input, scratch, 0, 1, token).ConfigureAwait(false) != 0)
            {
                throw new InvalidDataException("Unexpected extra git cat-file output.");
            }
            return true;
        }

#if NET10_0_OR_GREATER
        internal static ValueTask<int> ReadBytesAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken token) =>
            stream.ReadAsync(buffer.AsMemory(offset, count), token);
#else
        internal static Task<int> ReadBytesAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken token) =>
            stream.ReadAsync(buffer, offset, count, token);
#endif

        private static async Task<string?> ReadHeaderAsync(Stream input, byte[] scratch, CancellationToken token)
        {
            for (int i = 0; i < MaxHeaderBytes; i++)
            {
                if (await ReadBytesAsync(input, scratch, i, 1, token).ConfigureAwait(false) == 0)
                {
                    return null;
                }
                if (scratch[i] == '\n')
                {
                    return Encoding.ASCII.GetString(scratch, 0, i);
                }
            }
            throw new InvalidDataException("Oversized blob header.");
        }

        private sealed class BlobStream(Stream input, long size) : Stream
        {
            private bool _closed;
            private long _remaining = size;
            public override long Length { get; } = size;
            public override long Position { get => Length - _remaining; set => throw new NotSupportedException(); }
            public override bool CanRead => !_closed;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                _closed = true;
                base.Dispose(disposing);
            }

            private void EnsureOpen()
            {
#if NET10_0_OR_GREATER
                ObjectDisposedException.ThrowIf(_closed, this);
#else
                if (_closed)
                {
                    throw new ObjectDisposedException(nameof(BlobStream));
                }
#endif
            }

#if NET10_0_OR_GREATER
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                EnsureOpen();
                if (_remaining == 0 || buffer.IsEmpty)
                {
                    return 0;
                }
                return Advance(await input.ReadAsync(buffer.Slice(0, (int)Math.Min(buffer.Length, _remaining)), cancellationToken).ConfigureAwait(false));
            }
#endif

            public override int Read(byte[] buffer, int offset, int count)
            {
                EnsureOpen();
                if (_remaining == 0 || count == 0)
                {
                    return 0;
                }
                return Advance(input.Read(buffer, offset, (int)Math.Min(count, _remaining)));
            }

            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                EnsureOpen();
                if (_remaining == 0 || count == 0)
                {
                    return 0;
                }
                return Advance(await ReadBytesAsync(input, buffer, offset, (int)Math.Min(count, _remaining), cancellationToken).ConfigureAwait(false));
            }

            internal async Task DrainAsync(byte[] scratch, CancellationToken token)
            {
                _closed = true;
                while (_remaining > 0)
                {
                    Advance(await ReadBytesAsync(input, scratch, 0, (int)Math.Min(scratch.Length, _remaining), token).ConfigureAwait(false));
                }
            }

            private int Advance(int count)
            {
                if (count == 0)
                {
                    throw new InvalidDataException("Truncated blob payload.");
                }
                _remaining -= count;
                return count;
            }
        }
    }
}
