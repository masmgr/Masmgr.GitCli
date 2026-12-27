using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations for reading file contents (blobs) and tree listings at specific commits or tags.
    /// Supports single-file and batched reads via <c>git cat-file</c>.
    /// </summary>
    public sealed partial class ObjectOperations
    {
        private const int EstimatedCharactersPerSpec = 64;

        private static readonly string[] CatFileBatchArgs = { "cat-file", "--batch", "--buffer" };
        private static readonly Encoding DefaultUtf8 = new UTF8Encoding(false);

        private readonly GitRepositoryContext _context;

        internal ObjectOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        /// <summary>
        /// Reads raw bytes of a file at the specified revision (commit SHA, tag, or branch).
        /// Returns null if the path does not exist at that revision.
        /// </summary>
        public async Task<byte[]?> ReadFileBytesAsync(
            string revisionSpec,
            string filePath,
            CancellationToken cancellationToken = default)
        {
            return await ReadBytesCoreAsync(revisionSpec, filePath, _context.CreateReadBudget(batch: false),
                cancellationToken).ConfigureAwait(false);
        }

        private async Task<byte[]?> ReadBytesCoreAsync(string revisionSpec, string filePath,
            BlobReadBudget budget, CancellationToken token)
        {
            var spec = ValidateFileSpec(revisionSpec, filePath);
            if (_context.Executor is CliWrapGitCommandExecutor)
            {
                return await ReadSingleAsync(spec, (stream, ct) => BlobBatchReader.BufferAsync(stream, budget, ct),
                    token).ConfigureAwait(false);
            }

            // Custom executors retain the binary request contract and own the original allocation.
            var args = new[] { "cat-file", "blob", spec };
            var result = await _context.RunBinaryAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (IsMissingObjectError(result.StandardError))
                {
                    return null;
                }

                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            budget.Reserve(result.StandardOutput.LongLength);
            return result.StandardOutput;
        }

        private async Task<T?> ReadSingleAsync<T>(string spec, Func<Stream, CancellationToken, Task<T?>> read,
            CancellationToken cancellationToken) where T : class
        {
            // A line break cannot be sent through the line-delimited batch protocol.
            if (spec.IndexOfAny(ParserPrimitives.LineSeparators) >= 0)
            {
                var args = new[] { "rev-parse", "--verify", "--quiet", spec };
                var resolved = await _context.RunAsync(args, throwOnNonZeroExitCode: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (resolved.ExitCode == 1 && string.IsNullOrEmpty(resolved.StandardError))
                {
                    return null;
                }
                if (!resolved.IsSuccess)
                {
                    throw GitRepositoryContext.CreateClassifiedException(resolved, args);
                }
                spec = new ObjectId(resolved.StandardOutput).Sha;
            }

            T? value = null;
            await RunBatchAsync(spec + "\n", (output, token) =>
                BlobBatchReader.ProcessPathsAsync(output, new[] { spec }, async (_, stream, ct) =>
                {
                    if (stream != null)
                    {
                        value = await read(stream, ct).ConfigureAwait(false);
                    }
                }, token), cancellationToken).ConfigureAwait(false);
            return value;
        }

        private static string ValidateFileSpec(string revisionSpec, string filePath)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            Guard.NotNullOrWhiteSpace(filePath, nameof(filePath), "File path cannot be empty.");
            return BuildObjectSpec(revisionSpec, filePath);
        }

        /// <summary>Synchronous wrapper for <see cref="ReadFileBytesAsync"/>.</summary>
        public byte[]? ReadFileBytes(string revisionSpec, string filePath) =>
            SyncRunner.Run(() => ReadFileBytesAsync(revisionSpec, filePath));

        /// <summary>
        /// Streams raw bytes of a file at the specified revision directly into <paramref name="destination"/>
        /// without buffering the entire file in memory.
        /// Returns <see langword="true"/> if the file existed and was copied; <see langword="false"/> if not found.
        /// </summary>
        public async Task<bool> CopyFileToStreamAsync(
            string revisionSpec,
            string filePath,
            Stream destination,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            Guard.NotNullOrWhiteSpace(filePath, nameof(filePath), "File path cannot be empty.");
            Guard.NotNull(destination, nameof(destination));

            var spec = BuildObjectSpec(revisionSpec, filePath);
            var args = new[] { "cat-file", "blob", spec };
            var result = await _context.RunToStreamAsync(
                args,
                destination,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (IsMissingObjectError(result.StandardError))
                {
                    return false;
                }

                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            return true;
        }

        /// <summary>Synchronous wrapper for <see cref="CopyFileToStreamAsync"/>.</summary>
        public bool CopyFileToStream(string revisionSpec, string filePath, Stream destination) =>
            SyncRunner.Run(() => CopyFileToStreamAsync(revisionSpec, filePath, destination));

        /// <summary>
        /// Reads text content of a file at the specified revision using UTF-8 (or the supplied encoding).
        /// Byte order marks (BOM) are automatically detected and stripped.
        /// Returns <see langword="null"/> if the path does not exist at that revision.
        /// </summary>
        public async Task<string?> ReadFileTextAsync(
            string revisionSpec,
            string filePath,
            Encoding? encoding = null,
            CancellationToken cancellationToken = default)
        {
            var budget = _context.CreateReadBudget(batch: false);
            if (_context.Executor is CliWrapGitCommandExecutor)
            {
                var spec = ValidateFileSpec(revisionSpec, filePath);
                return await ReadSingleAsync<string>(spec, async (stream, token) =>
                {
                    budget.Reserve(stream.Length);
                    return await DecodeAsync(stream, encoding, token).ConfigureAwait(false);
                }, cancellationToken).ConfigureAwait(false);
            }

            var bytes = await ReadBytesCoreAsync(revisionSpec, filePath, budget, cancellationToken).ConfigureAwait(false);
            if (bytes == null)
            {
                return null;
            }
            using var stream = new MemoryStream(bytes, writable: false);
            return await DecodeAsync(stream, encoding, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<string> DecodeAsync(Stream stream, Encoding? encoding, CancellationToken token)
        {
            const int decodeBufferSize = 32 * 1024;
            using var reader = new StreamReader(stream, encoding ?? DefaultUtf8, detectEncodingFromByteOrderMarks: true,
                bufferSize: decodeBufferSize, leaveOpen: true);
#if NET10_0_OR_GREATER
            return await reader.ReadToEndAsync(token).ConfigureAwait(false);
#else
            var text = new StringBuilder();
            var chars = new char[decodeBufferSize];
            int count;
            while ((count = await reader.ReadAsync(chars, 0, chars.Length).ConfigureAwait(false)) != 0)
            {
                token.ThrowIfCancellationRequested();
                text.Append(chars, 0, count);
            }
            return text.ToString();
#endif
        }

        /// <summary>Synchronous wrapper for <see cref="ReadFileTextAsync"/>.</summary>
        public string? ReadFileText(string revisionSpec, string filePath, Encoding? encoding = null) =>
            SyncRunner.Run(() => ReadFileTextAsync(revisionSpec, filePath, encoding));

        /// <summary>
        /// Reads raw bytes of multiple files at the specified revision using <c>git cat-file --batch</c>. Paths with line breaks are read individually.
        /// Missing files are mapped to null.
        /// </summary>
        public async Task<IReadOnlyDictionary<string, byte[]?>> ReadFilesBatchAsync(
            string revisionSpec,
            IEnumerable<string> filePaths,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            Guard.NotNull(filePaths, nameof(filePaths));

            cancellationToken.ThrowIfCancellationRequested();
            var uniquePaths = filePaths
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.Ordinal);

            if (revisionSpec.IndexOfAny(ParserPrimitives.LineSeparators) >= 0)
            {
                throw new ArgumentException("Batch revisions cannot contain line breaks.", nameof(revisionSpec));
            }

            var budget = _context.CreateReadBudget(batch: true);
            var results = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
            var batch = new List<string>();

            foreach (var path in uniquePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (path.IndexOf('\0') >= 0)
                {
                    throw new ArgumentException("File paths cannot contain NUL.", nameof(filePaths));
                }

                if (path.IndexOfAny(ParserPrimitives.LineSeparators) >= 0)
                {
                    results[path] = await ReadBytesCoreAsync(revisionSpec, path, budget, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                batch.Add(path);
            }

            if (batch.Count == 0)
            {
                return results;
            }

            if (batch.Count >= TreeQueryThreshold && revisionSpec.IndexOf(':') < 0)
            {
                using var lease = await _context.LockAsync(false, cancellationToken).ConfigureAwait(false);
                var locked = new ObjectOperations(lease.Context);
                if (await locked.TryReadTreeAsync(revisionSpec, batch, results, budget, cancellationToken).ConfigureAwait(false))
                {
                    return results;
                }
            }

            var specs = new List<string>(batch.Count);
            var stdinBuilder = new StringBuilder(batch.Count * EstimatedCharactersPerSpec);
            foreach (var path in batch)
            {
                var spec = BuildObjectSpec(revisionSpec, path);
                specs.Add(spec);
                stdinBuilder.Append(spec).Append('\n');
            }
            if (_context.Executor is CliWrapGitCommandExecutor)
            {
                await RunBatchAsync(stdinBuilder.ToString(), (output, token) =>
                    BlobBatchReader.ReadPathsAsync(output, batch, specs, results, budget, token), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                // Custom executors already provide the entire response. Validate sizes before allocating.
                var result = await _context.RunBinaryAsync(CatFileBatchArgs, stdinBuilder.ToString(),
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                CatFileBatchParser.ParseInto(result.StandardOutput, batch, results, specs, budget);
            }
            return results;
        }

        /// <summary>Synchronous wrapper for <see cref="ReadFilesBatchAsync"/>.</summary>
        public IReadOnlyDictionary<string, byte[]?> ReadFilesBatch(string revisionSpec, IEnumerable<string> filePaths) =>
            SyncRunner.Run(() => ReadFilesBatchAsync(revisionSpec, filePaths));

        /// <summary>
        /// Lists all file paths in the tree at the specified revision (recursively).
        /// </summary>
        public async Task<IReadOnlyList<string>> ListTreeAsync(
            string revisionSpec,
            string? subPath = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");

            var args = new List<string> { "ls-tree", "-r", "--name-only", "-z", revisionSpec };
            if (!string.IsNullOrWhiteSpace(subPath))
            {
                args.Add("--");
                args.Add(NormalizeGitPath(subPath!));
            }

            var result = await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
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
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            Guard.NotNullOrWhiteSpace(outputFilePath, nameof(outputFilePath), "Output file path cannot be empty.");

            var fullOutputPath = Path.GetFullPath(outputFilePath);
            var parentDir = Path.GetDirectoryName(fullOutputPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            options ??= new ArchiveOptions();
            var formatStr = options.Format == ArchiveFormat.Tar ? "tar" : "zip";
            var args = new List<string>
            {
                "archive",
                "--format=" + formatStr,
                "--output=" + fullOutputPath
            };

            if (!string.IsNullOrWhiteSpace(options.Prefix))
            {
                args.Add("--prefix=" + options.Prefix);
            }

            args.Add(revisionSpec);

            if (options.PathSpec != null && options.PathSpec.Count > 0)
            {
                args.Add("--");
                foreach (var path in options.PathSpec)
                {
                    args.Add(NormalizeGitPath(path));
                }
            }

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="ExportArchiveAsync"/>.</summary>
        public void ExportArchive(string revisionSpec, string outputFilePath, ArchiveOptions? options = null) =>
            SyncRunner.Run(() => ExportArchiveAsync(revisionSpec, outputFilePath, options));

        private static string BuildObjectSpec(string revisionSpec, string filePath)
        {
            return revisionSpec + ":" + NormalizeGitPath(filePath);
        }

        private static string NormalizeGitPath(string path)
        {
            return path.Replace('\\', '/').TrimStart('/');
        }

        private static bool IsMissingObjectError(string stderr)
        {
            return stderr.IndexOf("Not a valid object name", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stderr.IndexOf("does not exist in", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   stderr.IndexOf("exists on disk, but not in", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
