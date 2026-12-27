using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    /// <summary>
    /// Operations for reading file contents (blobs) and tree listings at specific commits or tags.
    /// Supports single-file and batched reads via <c>git cat-file</c>.
    /// </summary>
    public sealed partial class ObjectOperations
    {
        private readonly GitRepositoryContext _context;
        private readonly FileContentReader _reader;

        internal ObjectOperations(GitRepositoryContext context)
        {
            _context = context;
            _reader = new FileContentReader(context);
        }

        /// <summary>
        /// Reads raw file bytes at a commit, tag or branch into a caller-owned array.
        /// Returns <see langword="null"/> if the revision or path is missing.
        /// </summary>
        /// <exception cref="InvalidDataException">A requested path identifies a directory instead of a blob.</exception>
        public Task<byte[]?> ReadFileBytesAsync(
            string revisionSpec,
            string filePath,
            CancellationToken cancellationToken = default) =>
            _reader.ReadBytesAsync(revisionSpec, filePath, _context.CreateReadBudget(batch: false), cancellationToken);

        /// <summary>Synchronous wrapper for <see cref="ReadFileBytesAsync"/>.</summary>
        public byte[]? ReadFileBytes(string revisionSpec, string filePath) =>
            SyncRunner.Run(() => ReadFileBytesAsync(revisionSpec, filePath));

        /// <summary>
        /// Streams raw bytes of a file at the specified revision directly into <paramref name="destination"/>
        /// without buffering the entire file in memory.
        /// Returns <see langword="true"/> on success or <see langword="false"/> if the revision or path is missing.
        /// </summary>
        /// <exception cref="InvalidDataException">A requested path identifies a directory instead of a blob.</exception>
        public Task<bool> CopyFileToStreamAsync(
            string revisionSpec,
            string filePath,
            Stream destination,
            CancellationToken cancellationToken = default) =>
            _reader.CopyFileToStreamAsync(revisionSpec, filePath, destination, cancellationToken);

        /// <summary>Synchronous wrapper for <see cref="CopyFileToStreamAsync"/>.</summary>
        public bool CopyFileToStream(string revisionSpec, string filePath, Stream destination) =>
            SyncRunner.Run(() => CopyFileToStreamAsync(revisionSpec, filePath, destination));

        /// <summary>
        /// Reads text content of a file at the specified revision using UTF-8 (or the supplied encoding).
        /// Byte order marks (BOM) are automatically detected and stripped.
        /// Returns <see langword="null"/> if the revision or path is missing.
        /// </summary>
        /// <exception cref="InvalidDataException">A requested path identifies a directory instead of a blob.</exception>
        public Task<string?> ReadFileTextAsync(
            string revisionSpec,
            string filePath,
            Encoding? encoding = null,
            CancellationToken cancellationToken = default) =>
            _reader.ReadFileTextAsync(revisionSpec, filePath, encoding, cancellationToken);

        /// <summary>Synchronous wrapper for <see cref="ReadFileTextAsync"/>.</summary>
        public string? ReadFileText(string revisionSpec, string filePath, Encoding? encoding = null) =>
            SyncRunner.Run(() => ReadFileTextAsync(revisionSpec, filePath, encoding));

        /// <summary>
        /// Reads raw bytes of multiple files at the specified revision using <c>git cat-file --batch</c>. Paths with line breaks are read individually.
        /// Each distinct path key has an independent array. A missing revision or path produces a null value for each affected entry.
        /// </summary>
        /// <exception cref="InvalidDataException">A requested path identifies a directory instead of a blob.</exception>
        public Task<IReadOnlyDictionary<string, byte[]?>> ReadFilesBatchAsync(
            string revisionSpec,
            IEnumerable<string> filePaths,
            CancellationToken cancellationToken = default) =>
            FileBatchReader.ReadAsync(_context, revisionSpec, filePaths, cancellationToken);

        /// <summary>Synchronous wrapper for <see cref="ReadFilesBatchAsync"/>.</summary>
        public IReadOnlyDictionary<string, byte[]?> ReadFilesBatch(string revisionSpec, IEnumerable<string> filePaths) =>
            SyncRunner.Run(() => ReadFilesBatchAsync(revisionSpec, filePaths));

        /// <summary>
        /// Lists file paths recursively, optionally restricted to a literal tree path.
        /// </summary>
        public async Task<IReadOnlyList<string>> ListTreeAsync(
            string revisionSpec,
            string? subPath = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");

            var args = new List<string> { "ls-tree", "-r", "--name-only", "-z", revisionSpec };
            if (subPath != null)
            {
                args.Insert(0, "--literal-pathspecs");
                args.Add("--");
                args.Add(RepositoryPaths.NormalizeTreePath(subPath, nameof(subPath)));
            }

            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(result.StandardOutput))
            {
                return Array.Empty<string>();
            }

            return result.StandardOutput.Split(ParserPrimitives.NullSeparator, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>Synchronous wrapper for <see cref="ListTreeAsync"/>.</summary>
        public IReadOnlyList<string> ListTree(string revisionSpec, string? subPath = null) =>
            SyncRunner.Run(() => ListTreeAsync(revisionSpec, subPath));

        /// <summary>
        /// Exports files from the specified revision (commit, tag, or branch) directly into a ZIP or TAR archive
        /// using <c>git archive</c> without loading all file contents into memory.
        /// </summary>
        public Task ExportArchiveAsync(
            string revisionSpec,
            string outputFilePath,
            ArchiveOptions? options = null,
            CancellationToken cancellationToken = default) =>
            ArchiveOperations.ExportAsync(_context, revisionSpec, outputFilePath, options, cancellationToken);

        /// <summary>Synchronous wrapper for <see cref="ExportArchiveAsync"/>.</summary>
        public void ExportArchive(string revisionSpec, string outputFilePath, ArchiveOptions? options = null) =>
            SyncRunner.Run(() => ExportArchiveAsync(revisionSpec, outputFilePath, options));
    }
}
