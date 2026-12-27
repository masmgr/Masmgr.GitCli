using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Operations;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli
{
    /// <summary>Reads repository content by commit object or ID.</summary>
    public static class ObjectExtensions
    {
        /// <summary>Reads file bytes at a commit.</summary>
        public static Task<byte[]?> ReadFileBytesAsync(this ObjectOperations objects, ICommitReference commit, string filePath, CancellationToken cancellationToken = default) =>
            Guard.NotNull(objects, nameof(objects)).ReadFileBytesAsync(Guard.NotNull(commit, nameof(commit)).Sha, filePath, cancellationToken);

        /// <summary>Reads file bytes at a commit.</summary>
        public static byte[]? ReadFileBytes(this ObjectOperations objects, ICommitReference commit, string filePath) =>
            SyncRunner.Run(() => objects.ReadFileBytesAsync(commit, filePath));

        /// <summary>Reads text at a commit.</summary>
        public static Task<string?> ReadFileTextAsync(this ObjectOperations objects, ICommitReference commit, string filePath, Encoding? encoding = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(objects, nameof(objects)).ReadFileTextAsync(Guard.NotNull(commit, nameof(commit)).Sha, filePath, encoding, cancellationToken);

        /// <summary>Reads text at a commit.</summary>
        public static string? ReadFileText(this ObjectOperations objects, ICommitReference commit, string filePath, Encoding? encoding = null) =>
            SyncRunner.Run(() => objects.ReadFileTextAsync(commit, filePath, encoding));

        /// <summary>Copies file content at a commit to a stream.</summary>
        public static Task<bool> CopyFileToStreamAsync(this ObjectOperations objects, ICommitReference commit, string filePath, Stream destination, CancellationToken cancellationToken = default) =>
            Guard.NotNull(objects, nameof(objects)).CopyFileToStreamAsync(Guard.NotNull(commit, nameof(commit)).Sha, filePath, destination, cancellationToken);

        /// <summary>Copies file content at a commit to a stream.</summary>
        public static bool CopyFileToStream(this ObjectOperations objects, ICommitReference commit, string filePath, Stream destination) =>
            SyncRunner.Run(() => objects.CopyFileToStreamAsync(commit, filePath, destination));

        /// <summary>Reads multiple files at a commit.</summary>
        public static Task<IReadOnlyDictionary<string, byte[]?>> ReadFilesBatchAsync(this ObjectOperations objects, ICommitReference commit, IEnumerable<string> filePaths, CancellationToken cancellationToken = default) =>
            Guard.NotNull(objects, nameof(objects)).ReadFilesBatchAsync(Guard.NotNull(commit, nameof(commit)).Sha, filePaths, cancellationToken);

        /// <summary>Reads multiple files at a commit.</summary>
        public static IReadOnlyDictionary<string, byte[]?> ReadFilesBatch(this ObjectOperations objects, ICommitReference commit, IEnumerable<string> filePaths) =>
            SyncRunner.Run(() => objects.ReadFilesBatchAsync(commit, filePaths));

        /// <summary>Lists paths at a commit.</summary>
        public static Task<IReadOnlyList<string>> ListTreeAsync(this ObjectOperations objects, ICommitReference commit, string? subPath = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(objects, nameof(objects)).ListTreeAsync(Guard.NotNull(commit, nameof(commit)).Sha, subPath, cancellationToken);

        /// <summary>Lists paths at a commit.</summary>
        public static IReadOnlyList<string> ListTree(this ObjectOperations objects, ICommitReference commit, string? subPath = null) =>
            SyncRunner.Run(() => objects.ListTreeAsync(commit, subPath));

        /// <summary>Exports an archive at a commit.</summary>
        public static Task ExportArchiveAsync(this ObjectOperations objects, ICommitReference commit, string outputFilePath, ArchiveOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(objects, nameof(objects)).ExportArchiveAsync(Guard.NotNull(commit, nameof(commit)).Sha, outputFilePath, options, cancellationToken);

        /// <summary>Exports an archive at a commit.</summary>
        public static void ExportArchive(this ObjectOperations objects, ICommitReference commit, string outputFilePath, ArchiveOptions? options = null) =>
            SyncRunner.Run(() => objects.ExportArchiveAsync(commit, outputFilePath, options));
    }
}
