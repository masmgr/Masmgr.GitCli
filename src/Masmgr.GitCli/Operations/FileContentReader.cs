using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    internal sealed class FileContentReader(GitRepositoryContext context)
    {
        private static readonly Encoding DefaultUtf8 = new UTF8Encoding(false);

        internal async Task<byte[]?> ReadBytesAsync(string revisionSpec, string filePath,
            BlobReadBudget budget, CancellationToken token)
        {
            var spec = ValidateFileSpec(revisionSpec, filePath);
            return await ReadBytesBySpecAsync(spec, budget, token).ConfigureAwait(false);
        }

        internal async Task<byte[]?> ReadBytesBySpecAsync(string spec, BlobReadBudget budget, CancellationToken token)
        {
            if (context.SupportsStreamingReads)
            {
                return await ReadSingleAsync(spec, (stream, ct) => BlobBatchReader.BufferAsync(stream, budget, ct),
                    token).ConfigureAwait(false);
            }

            // Only arrays returned to callers need a copy. Streaming reads already allocate their own.
            using var lease = await context.AcquireReadAsync(token).ConfigureAwait(false);
            var bytes = await ReadExecutorBufferAsync(lease, spec, budget, token).ConfigureAwait(false);
            return bytes == null ? null : (byte[])bytes.Clone();
        }

        private static async Task<byte[]?> ReadExecutorBufferAsync(
            GitRepositoryContext.Lease lease, string spec, BlobReadBudget budget, CancellationToken token)
        {
            var args = new[] { "cat-file", "blob", spec };
            var result = await lease.ReadBinaryAsync(args, token).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                EnsureMissingOrThrow(GitRepositoryContext.CreateClassifiedException(result, args));
                return null;
            }

            budget.Reserve(result.StandardOutput.LongLength);
            return result.StandardOutput;
        }

        private async Task<T?> ReadSingleAsync<T>(string spec, Func<Stream, CancellationToken, Task<T?>> read,
            CancellationToken cancellationToken) where T : class
        {
            T? value = null;
            async Task ConsumeAsync(Stream? stream, CancellationToken token)
            {
                if (stream != null)
                {
                    value = await read(stream, token).ConfigureAwait(false);
                }
            }

            if (spec.IndexOfAny(ParserPrimitives.LineSeparators) < 0)
            {
                await BlobBatchExecutor.ProcessPathAsync(context, spec, ConsumeAsync, cancellationToken).ConfigureAwait(false);
                return value;
            }

            // Resolve line breaks outside the line-delimited protocol, holding one slot through cat-file.
            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var id = await ResolveFileSpecAsync(lease.Context, spec, cancellationToken).ConfigureAwait(false);
            if (id != null)
            {
                await BlobBatchExecutor.ProcessAsync(lease.Context, new[] { id }, (_, stream, ct) => ConsumeAsync(stream, ct),
                    cancellationToken).ConfigureAwait(false);
            }
            return value;
        }

        private static async Task<ObjectId?> ResolveFileSpecAsync(
            GitRepositoryContext context, string spec, CancellationToken cancellationToken)
        {
            var args = new[] { "rev-parse", "--verify", "--quiet", spec };
            var resolved = await context.QueryAsync(args, throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (resolved.IsQuietMiss)
            {
                return null;
            }
            if (!resolved.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(resolved, args);
            }

            return ParserPrimitives.ParseObjectId(resolved.StandardOutput);
        }

        private static string ValidateFileSpec(string revisionSpec, string filePath)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            return new TreePath(filePath, nameof(filePath)).ToObjectSpec(revisionSpec);
        }

        internal async Task<bool> CopyFileToStreamAsync(
            string revisionSpec,
            string filePath,
            Stream destination,
            CancellationToken cancellationToken = default)
        {
            var spec = ValidateFileSpec(revisionSpec, filePath);
            Guard.NotNull(destination, nameof(destination));
            var args = new[] { "cat-file", "blob", spec };
            var result = await context.ReadToStreamAsync(
                args,
                destination,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                EnsureMissingOrThrow(GitRepositoryContext.CreateClassifiedException(result, args));
                return false;
            }

            return true;
        }

        internal async Task<string?> ReadFileTextAsync(
            string revisionSpec,
            string filePath,
            Encoding? encoding = null,
            CancellationToken cancellationToken = default)
        {
            var budget = context.CreateReadBudget(batch: false);
            var spec = ValidateFileSpec(revisionSpec, filePath);
            if (context.SupportsStreamingReads)
            {
                return await ReadSingleAsync<string>(spec, async (stream, token) =>
                {
                    budget.Reserve(stream.Length);
                    return await DecodeAsync(stream, encoding, token).ConfigureAwait(false);
                }, cancellationToken).ConfigureAwait(false);
            }

            using var lease = await context.AcquireReadAsync(cancellationToken).ConfigureAwait(false);
            var bytes = await ReadExecutorBufferAsync(lease, spec, budget, cancellationToken).ConfigureAwait(false);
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

        // Direct cat-file blob reads have no structured "missing" record. Accept only
        // Git's lookup diagnostics and keep all other failures visible to the caller.
        private static void EnsureMissingOrThrow(GitException error)
        {
            if (error.ExitCode == GitException.FatalExitCode)
            {
                if (GitDiagnostics.IsMissingObject(error.StandardError))
                {
                    return;
                }
                if (GitDiagnostics.IsNonBlob(error.StandardError))
                {
                    throw new InvalidDataException("Expected a blob in git cat-file output.", error);
                }
            }
            throw error;
        }
    }
}
