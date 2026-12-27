using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses the raw binary stdout stream of `git cat-file --batch`.
    /// Each entry is either "&lt;spec&gt; missing\n" or "&lt;oid&gt; &lt;type&gt; &lt;size&gt;\n&lt;size bytes&gt;\n".
    /// </summary>
    public static class CatFileBatchParser
    {
        /// <summary>
        /// Parses raw <c>git cat-file --batch</c> output into a dictionary mapping each requested key to its payload bytes (or <see langword="null"/> if missing).
        /// </summary>
        public static IReadOnlyDictionary<string, byte[]?> Parse(
            byte[] rawOutput,
            IReadOnlyList<string> requestedKeys)
        {
            var results = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
            if (rawOutput == null || requestedKeys == null || requestedKeys.Count == 0)
            {
                return results;
            }

            // This public parser tolerates incomplete input. Repository reads use BlobBatchReader
            // to validate complete responses against each request and enforce memory limits.
            var offset = 0;
            for (var i = 0; i < requestedKeys.Count; i++)
            {
                var key = requestedKeys[i];
                if (!TryReadHeaderLine(rawOutput, ref offset, out var headerLine))
                {
                    results[key] = null;
                    break;
                }

                if (!TryParseObjectSize(headerLine, out var size))
                {
                    results[key] = null;
                    continue;
                }

                if (!TryReadPayload(rawOutput, ref offset, size, out var payload))
                {
                    results[key] = null;
                    break;
                }

                results[key] = payload;
            }

            return results;
        }

        internal static bool TryParseHeader(string header, string expectedSpec, out int size)
        {
            if (!TryParseObjectSize(header, out size))
            {
                if (header != expectedSpec + " missing" && header != expectedSpec + " ambiguous")
                {
                    throw new InvalidDataException("Malformed git cat-file header.");
                }
                return false;
            }
            if (!IsBlobHeader(header))
            {
                throw new InvalidDataException("Expected a blob in git cat-file output.");
            }
            return true;
        }

        private static bool IsBlobHeader(string header)
        {
            int delimiter = header.IndexOf(" blob ", StringComparison.Ordinal);
            return delimiter > 0 && Models.ObjectId.TryParse(header.Substring(0, delimiter), out _);
        }

        private static bool TryReadHeaderLine(byte[] buffer, ref int offset, out string headerLine)
        {
            headerLine = string.Empty;
            if (offset >= buffer.Length)
            {
                return false;
            }

            var newlineIndex = Array.IndexOf(buffer, (byte)'\n', offset);
            if (newlineIndex < 0)
            {
                return false;
            }

            var headerLength = newlineIndex - offset;
            if (headerLength > 0 && buffer[newlineIndex - 1] == (byte)'\r')
            {
                headerLength--;
            }

            headerLine = Encoding.UTF8.GetString(buffer, offset, headerLength);
            offset = newlineIndex + 1;
            return true;
        }

        private static bool TryReadPayload(byte[] buffer, ref int offset, int size, out byte[] payload)
        {
            payload = Array.Empty<byte>();
            if (size < 0 || offset > buffer.Length - size)
            {
                return false;
            }

            payload = new byte[size];
            Buffer.BlockCopy(buffer, offset, payload, 0, size);
            offset += size;

            // Consume trailing LF separator emitted by git cat-file --batch after each object payload.
            if (offset >= buffer.Length || buffer[offset++] != (byte)'\n')
            {
                return false;
            }

            return true;
        }

        private static bool TryParseObjectSize(string headerLine, out int size)
        {
            size = 0;
            if (string.IsNullOrEmpty(headerLine) ||
                headerLine.EndsWith(" missing", StringComparison.Ordinal) ||
                headerLine.EndsWith(" ambiguous", StringComparison.Ordinal))
            {
                return false;
            }

            // Format: "<oid> <type> <size>"
            var lastSpace = headerLine.LastIndexOf(' ');
            var firstSpace = headerLine.IndexOf(' ');
            if (firstSpace <= 0 || lastSpace <= firstSpace || lastSpace + 1 >= headerLine.Length)
            {
                return false;
            }

            var sizeStr = headerLine.Substring(lastSpace + 1);
            return int.TryParse(sizeStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out size) && size >= 0;
        }
    }
}
