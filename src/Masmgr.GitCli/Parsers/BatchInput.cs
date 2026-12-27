using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Masmgr.GitCli.Parsers
{
    // Headers and payloads share one cursor. A read can contain several complete objects.
    internal sealed class BatchInput(Stream source, int capacity)
    {
        // Bound individual reads even for multi-megabyte blobs.
        private const int MaxReadSize = 64 * 1024;
        private readonly byte[] _buffer = new byte[capacity];
        private int _start;
        private int _end;

        internal int Available => _end - _start;

#if NET10_0_OR_GREATER
        internal static ValueTask<int> ReadBytesAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken token) =>
            stream.ReadAsync(buffer.AsMemory(offset, count), token);
#else
        internal static Task<int> ReadBytesAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken token) =>
            stream.ReadAsync(buffer, offset, count, token);
#endif

        internal async ValueTask ExpectTerminatorAsync(CancellationToken token)
        {
            if ((Available == 0 && !await RefillAsync(token).ConfigureAwait(false)) || _buffer[_start++] != '\n')
            {
                throw new InvalidDataException("Missing blob terminator.");
            }
        }

        internal async ValueTask ExpectEndAsync(CancellationToken token)
        {
            if (Available != 0 || await RefillAsync(token).ConfigureAwait(false))
            {
                throw new InvalidDataException("Unexpected extra git cat-file output.");
            }
        }

        internal async Task EnsurePrefixAsync(int count, CancellationToken token)
        {
            while (Available < count)
            {
                if (!await RefillAsync(token).ConfigureAwait(false))
                {
                    throw new InvalidDataException("Truncated blob payload.");
                }
            }
        }

        private async ValueTask<bool> RefillAsync(CancellationToken token)
        {
            int available = Available;
            if (available > 0)
            {
                Buffer.BlockCopy(_buffer, _start, _buffer, 0, available);
            }
            _start = 0;
            _end = available;
            int read = await ReadBytesAsync(source, _buffer, available,
                Math.Min(MaxReadSize, _buffer.Length - available), token).ConfigureAwait(false);
            _end += read;
            return read != 0;
        }

        internal async ValueTask<string?> ReadHeaderAsync(int limit, CancellationToken token)
        {
            int scanned = 0;
            while (true)
            {
                int available = Math.Min(_end - _start, limit);
                int newline = Array.IndexOf(_buffer, (byte)'\n', _start + scanned, available - scanned);
                if (newline >= 0)
                {
                    // Buffered executors can supply CRLF headers. Payload lengths count raw bytes.
                    int end = newline > _start && _buffer[newline - 1] == '\r' ? newline - 1 : newline;
                    var header = Encoding.UTF8.GetString(_buffer, _start, end - _start);
                    _start = newline + 1;
                    return header;
                }
                if (available == limit)
                {
                    throw new InvalidDataException("Oversized blob header.");
                }

                scanned = available;
                if (!await RefillAsync(token).ConfigureAwait(false))
                {
                    return null;
                }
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
            return source.ReadAsync(buffer.AsMemory(offset, Math.Min(count, MaxReadSize)), token);
#else
            return new ValueTask<int>(source.ReadAsync(buffer, offset, Math.Min(count, MaxReadSize), token));
#endif
        }

#if NET10_0_OR_GREATER
        internal ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (_start == _end)
            {
                return source.ReadAsync(buffer.Slice(0, Math.Min(buffer.Length, MaxReadSize)), token);
            }
            int copied = Math.Min(buffer.Length, _end - _start);
            _buffer.AsMemory(_start, copied).CopyTo(buffer);
            _start += copied;
            return new ValueTask<int>(copied);
        }
#endif
    }
}
