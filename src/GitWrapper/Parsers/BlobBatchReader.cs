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

                if (await input.ReadAsync(scratch, 0, 1, token).ConfigureAwait(false) != 1 || scratch[0] != '\n')
                {
                    throw new InvalidDataException("Missing blob terminator.");
                }
            }

            if (await input.ReadAsync(scratch, 0, 1, token).ConfigureAwait(false) != 0)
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

        internal static async Task<bool> ReadPathsAsync(Stream output, IReadOnlyList<string> paths,
            IReadOnlyList<string> specs, Dictionary<string, byte[]?> results, CancellationToken token)
        {
            // A missing or ambiguous response echoes the entire UTF-8 request.
            int limit = MaxHeaderBytes;
            foreach (var spec in specs)
            {
                limit = Math.Max(limit, Encoding.UTF8.GetByteCount(spec) + " ambiguous\n".Length);
            }
            var input = new BatchInput(output, Math.Max(InputBufferSize, limit));
            var separator = new byte[1];
            for (int i = 0; i < paths.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var header = await input.ReadHeaderAsync(limit, token).ConfigureAwait(false);
                if (header == null)
                {
                    return false;
                }
                if (!CatFileBatchParser.TryParseHeader(header, specs[i], out int size))
                {
                    results[paths[i]] = null;
                    continue;
                }

                var payload = new byte[size];
                int offset = 0;
                while (offset < size)
                {
                    int read = await input.ReadAsync(payload, offset, size - offset, token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        throw new InvalidDataException("Truncated blob payload.");
                    }
                    offset += read;
                }
                if (await input.ReadAsync(separator, 0, 1, token).ConfigureAwait(false) != 1 || separator[0] != '\n')
                {
                    throw new InvalidDataException("Missing blob terminator.");
                }
                results[paths[i]] = payload;
            }
            if (await input.ReadAsync(separator, 0, 1, token).ConfigureAwait(false) != 0)
            {
                throw new InvalidDataException("Unexpected extra git cat-file output.");
            }
            return true;
        }

        // Headers and payloads share one cursor. A read can contain several complete objects.
        private sealed class BatchInput(Stream source, int capacity)
        {
            private readonly byte[] _buffer = new byte[capacity];
            private int _start;
            private int _end;

            internal async ValueTask<string?> ReadHeaderAsync(int limit, CancellationToken token)
            {
                int scanned = 0;
                while (true)
                {
                    int available = Math.Min(_end - _start, limit);
                    int newline = Array.IndexOf(_buffer, (byte)'\n', _start + scanned, available - scanned);
                    if (newline >= 0)
                    {
                        var header = Encoding.UTF8.GetString(_buffer, _start, newline - _start);
                        _start = newline + 1;
                        return header;
                    }
                    if (available == limit)
                    {
                        throw new InvalidDataException("Oversized blob header.");
                    }

                    scanned = available;
                    if (available > 0)
                    {
                        Buffer.BlockCopy(_buffer, _start, _buffer, 0, available);
                    }
                    _start = 0;
                    _end = available;
                    int read = await ReadBytesAsync(source, _buffer, available, _buffer.Length - available, token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        return null;
                    }
                    _end += read;
                }
            }

            internal int Read(byte[] buffer, int offset, int count)
            {
                if (_start == _end)
                {
                    return source.Read(buffer, offset, count);
                }
                int copied = Math.Min(count, _end - _start);
                Buffer.BlockCopy(_buffer, _start, buffer, offset, copied);
                _start += copied;
                return copied;
            }

            internal ValueTask<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                if (_start != _end)
                {
                    return new ValueTask<int>(Read(buffer, offset, count));
                }
#if NET10_0_OR_GREATER
                return source.ReadAsync(buffer.AsMemory(offset, count), token);
#else
                return new ValueTask<int>(source.ReadAsync(buffer, offset, count, token));
#endif
            }

#if NET10_0_OR_GREATER
            internal ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                if (_start == _end)
                {
                    return source.ReadAsync(buffer, token);
                }
                int copied = Math.Min(buffer.Length, _end - _start);
                _buffer.AsMemory(_start, copied).CopyTo(buffer);
                _start += copied;
                return new ValueTask<int>(copied);
            }
#endif
        }

        private sealed class BlobStream(BatchInput input, long size) : Stream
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
                return Advance(await input.ReadAsync(buffer, offset, (int)Math.Min(count, _remaining), cancellationToken).ConfigureAwait(false));
            }

            internal async Task DrainAsync(byte[] scratch, CancellationToken token)
            {
                _closed = true;
                while (_remaining > 0)
                {
                    Advance(await input.ReadAsync(scratch, 0, (int)Math.Min(scratch.Length, _remaining), token).ConfigureAwait(false));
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
