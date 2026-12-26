using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations for reading file contents (blobs) and tree listings at specific commits or tags.
    /// Supports both single-file reads and high-throughput single-process batch reads via `git cat-file --batch`.
    /// </summary>
    public sealed class ObjectOperations
    {
        private static readonly string[] CatFileBatchArgs = { "cat-file", "--batch" };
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
            Guard.NotNullOrWhiteSpace(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            Guard.NotNullOrWhiteSpace(filePath, nameof(filePath), "File path cannot be empty.");

            var spec = BuildObjectSpec(revisionSpec, filePath);
            var result = await _context.RunBinaryAsync(
                new[] { "cat-file", "blob", spec },
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (IsMissingObjectError(result.StandardError))
                {
                    return null;
                }

                throw Exceptions.GitExceptionClassifier.Classify(
                    result.ExitCode,
                    string.Empty,
                    GitCommandSanitizer.SanitizeText(result.StandardError),
                    GitCommandSanitizer.FormatCommandForDisplay(new[] { "cat-file", "blob", spec }));
            }

            return result.StandardOutput;
        }

        public byte[]? ReadFileBytes(string revisionSpec, string filePath) =>
            SyncRunner.Run(() => ReadFileBytesAsync(revisionSpec, filePath));

        /// <summary>
        /// Reads text content of a file at the specified revision using UTF-8 (or the supplied encoding).
        /// Returns null if the path does not exist at that revision.
        /// </summary>
        public async Task<string?> ReadFileTextAsync(
            string revisionSpec,
            string filePath,
            Encoding? encoding = null,
            CancellationToken cancellationToken = default)
        {
            var bytes = await ReadFileBytesAsync(revisionSpec, filePath, cancellationToken).ConfigureAwait(false);
            if (bytes == null)
            {
                return null;
            }

            return (encoding ?? DefaultUtf8).GetString(bytes);
        }

        public string? ReadFileText(string revisionSpec, string filePath, Encoding? encoding = null) =>
            SyncRunner.Run(() => ReadFileTextAsync(revisionSpec, filePath, encoding));

        /// <summary>
        /// Reads raw bytes of multiple files at the specified revision in a single `git cat-file --batch` process.
        /// Missing files are mapped to null.
        /// </summary>
        public async Task<IReadOnlyDictionary<string, byte[]?>> ReadFilesBatchAsync(
            string revisionSpec,
            IEnumerable<string> filePaths,
            CancellationToken cancellationToken = default)
        {
            Guard.NotNullOrWhiteSpace(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            Guard.NotNull(filePaths, nameof(filePaths));

            var uniquePaths = filePaths
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (uniquePaths.Count == 0)
            {
                return new Dictionary<string, byte[]?>(StringComparer.Ordinal);
            }

            var stdinBuilder = new StringBuilder(uniquePaths.Count * 64);
            foreach (var path in uniquePaths)
            {
                stdinBuilder.Append(BuildObjectSpec(revisionSpec, path));
                stdinBuilder.Append('\n');
            }

            var result = await _context.RunBinaryAsync(
                CatFileBatchArgs,
                standardInput: stdinBuilder.ToString(),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return CatFileBatchParser.Parse(result.StandardOutput, uniquePaths);
        }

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
            Guard.NotNullOrWhiteSpace(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");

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

        public IReadOnlyList<string> ListTree(string revisionSpec, string? subPath = null) =>
            SyncRunner.Run(() => ListTreeAsync(revisionSpec, subPath));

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
