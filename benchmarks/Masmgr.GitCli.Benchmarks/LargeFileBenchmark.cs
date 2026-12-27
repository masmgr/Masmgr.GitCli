using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Operations;

namespace Masmgr.GitCli.Benchmarks
{
    internal static class LargeFileBenchmark
    {
        private const int MiB = 1024 * 1024;
        private const int BlockSize = 64 * 1024;

        // One scenario per process so peak working sets are independent.
        internal static void Run(GitRepository repo, string directory, string[] args)
        {
            if (args.Length < 3 || args.Length > 4 ||
                !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size <= 0)
            {
                throw new ArgumentException("Usage: --memory <bytes|text|copy|paths|ids|enum|callback> <MiB per file> [count]");
            }
            var mode = args[1];
            var count = args.Length == 4 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 1;
            if (count < 1 || (count != 1 && mode is "bytes" or "text" or "copy"))
            {
                throw new ArgumentException("Use a positive count and only one file for bytes, text or copy.");
            }

            var paths = Enumerable.Range(0, count).Select(i => "data" + i.ToString(CultureInfo.InvariantCulture)).ToArray();
            var ids = Prepare(repo, directory, paths, size);
            using var self = Process.GetCurrentProcess();
            var job = JobMetrics.Snapshot();
            GC.Collect();
            self.Refresh();
            var baseline = self.WorkingSet64;
            var timer = Stopwatch.StartNew();
            var (length, retained) = Read(repo.Objects, mode, paths, ids);
            timer.Stop();
            if (length != checked((long)size * MiB * count))
            {
                throw new InvalidDataException("Unexpected output length.");
            }
            self.Refresh();
            Console.WriteLine(FormattableString.Invariant(
                $"mode={mode} input_MiB={size}x{count} ms={timer.Elapsed.TotalMilliseconds:F1} baseline_MiB={baseline / (double)MiB:F1} peak_WS_MiB={self.PeakWorkingSet64 / (double)MiB:F1} {JobMetrics.Delta(job)}"));
            GC.KeepAlive(retained);
        }

        private static ObjectId[] Prepare(GitRepository repo, string directory, string[] paths, int size)
        {
            var block = Enumerable.Repeat((byte)'a', BlockSize).ToArray();
            for (int i = 0; i < paths.Length; i++)
            {
                using var file = File.Create(Path.Combine(directory, paths[i]));
                var prefix = System.Text.Encoding.ASCII.GetBytes(paths[i]);
                file.Write(prefix, 0, prefix.Length);
                for (long left = (long)size * MiB - prefix.Length; left > 0; left -= block.Length)
                {
                    file.Write(block, 0, (int)Math.Min(block.Length, left));
                }
            }
            repo.StageAll();
            var signature = new Signature("Benchmark", "bench@example.invalid", DateTimeOffset.UtcNow);
            repo.Commit("Large file fixture", signature, signature);
            return paths.Select(path => new ObjectId(repo.ExecuteRaw(new[] { "rev-parse", "HEAD:" + path }).StandardOutput)).ToArray();
        }

        private static (long Length, object? Retained) Read(ObjectOperations objects, string mode, string[] paths, ObjectId[] ids)
        {
            switch (mode)
            {
                case "bytes":
                    var bytes = objects.ReadFileBytes("HEAD", paths[0])!;
                    return (bytes.LongLength, bytes);
                case "text":
                    var text = objects.ReadFileText("HEAD", paths[0])!;
                    return (text.Length, text);
                case "paths":
                    var files = objects.ReadFilesBatch("HEAD", paths);
                    return (files.Values.Sum(value => value!.LongLength), files);
                case "ids":
                    var blobs = objects.ReadBlobsBatch(ids);
                    return (blobs.Values.Sum(value => value!.LongLength), blobs);
                case "enum":
                    return (objects.StreamBlobs(ids).Sum(pair => pair.Value!.LongLength), null);
                case "callback":
                    long total = 0;
                    objects.ProcessBlobs(ids, (_, stream) =>
                    {
                        stream!.CopyTo(Stream.Null, BlockSize);
                        total += stream.Position;
                    });
                    return (total, null);
                case "copy":
                    using (var sink = new CountingStream())
                    {
                        objects.CopyFileToStream("HEAD", paths[0], sink);
                        return (sink.Length, null);
                    }
                default:
                    throw new ArgumentException("Unknown memory benchmark.", nameof(mode));
            }
        }

        private sealed class CountingStream : Stream
        {
            private long _length;
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => _length;
            public override long Position { get => _length; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => _length += count;
        }
    }
}
