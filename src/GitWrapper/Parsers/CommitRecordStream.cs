using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    // git log -z terminates every field, including the message, with NUL. Decode
    // complete fields so split UTF-8 characters and embedded line endings survive.
    internal sealed class CommitRecordStream(Func<Commit, CancellationToken, Task> publish, CancellationToken stop) : Stream
    {
        private readonly string[] _fields = new string[LogParser.CommitFieldCount];
        private readonly MemoryStream _field = new MemoryStream();
        private int _index;

        internal bool HasOutput { get; private set; }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            SyncRunner.Run(() => WriteAsync(buffer, offset, count, stop));

#if NET10_0_OR_GREATER
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            System.Runtime.InteropServices.MemoryMarshal.TryGetArray(buffer, out var segment)
                ? new ValueTask(WriteAsync(segment.Array!, segment.Offset, segment.Count, cancellationToken))
                : base.WriteAsync(buffer, cancellationToken);
#endif

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            HasOutput |= count > 0;
            var end = offset + count;
            while (offset < end)
            {
                stop.ThrowIfCancellationRequested();
                cancellationToken.ThrowIfCancellationRequested();
                int delimiter = Array.IndexOf(buffer, (byte)0, offset, end - offset);
                if (delimiter < 0)
                {
                    _field.Write(buffer, offset, end - offset);
                    return;
                }

                _fields[_index++] = DecodeField(buffer, offset, delimiter - offset);
                offset = delimiter + 1;
                if (_index == _fields.Length)
                {
                    _index = 0;
                    var commit = LogParser.ParseFields(_fields);
                    if (commit != null)
                    {
                        await publish(commit, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        private string DecodeField(byte[] buffer, int offset, int count)
        {
            // Most fields fit in one write. Only assemble bytes for fragmented fields.
            if (_field.Length == 0)
            {
                return Encoding.UTF8.GetString(buffer, offset, count);
            }

            _field.Write(buffer, offset, count);
            var value = Encoding.UTF8.GetString(_field.GetBuffer(), 0, (int)_field.Length);
            _field.SetLength(0);
            return value;
        }

        internal void EnsureComplete()
        {
            if (_index != 0 || _field.Length != 0)
            {
                throw LogParser.TruncatedRecord();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _field.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
