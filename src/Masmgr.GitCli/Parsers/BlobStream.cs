using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Masmgr.GitCli.Parsers
{
    internal sealed class BlobStream(BatchInput input, long size) : Stream
    {
        private const int MaxBomBytes = 4;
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
            // Keep the initial BOM together even when the pipe splits it across reads.
            if (Position == 0 && input.Available < MaxBomBytes)
            {
                await input.EnsurePrefixAsync((int)Math.Min(_remaining, Math.Min(MaxBomBytes, buffer.Length)), cancellationToken).ConfigureAwait(false);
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
            if (Position == 0 && input.Available < MaxBomBytes)
            {
                await input.EnsurePrefixAsync((int)Math.Min(_remaining, Math.Min(MaxBomBytes, count)), cancellationToken).ConfigureAwait(false);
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
