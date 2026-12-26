using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses the raw binary stdout stream of `git cat-file --batch`.
    /// Each entry is either "&lt;spec&gt; missing\n" or "&lt;oid&gt; &lt;type&gt; &lt;size&gt;\n&lt;size bytes&gt;\n".
    /// </summary>
    public static class CatFileBatchParser
    {
        public static IReadOnlyDictionary<string, byte[]?> Parse(
            byte[] rawOutput,
            IReadOnlyList<string> requestedKeys)
        {
            var results = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
            if (rawOutput == null || requestedKeys == null || requestedKeys.Count == 0)
            {
                return results;
            }

            var offset = 0;
            for (var i = 0; i < requestedKeys.Count; i++)
            {
                var key = requestedKeys[i];
                if (offset >= rawOutput.Length)
                {
                    results[key] = null;
                    continue;
                }

                var newlineIndex = Array.IndexOf(rawOutput, (byte)'\n', offset);
                if (newlineIndex < 0)
                {
                    results[key] = null;
                    break;
                }

                var headerLength = newlineIndex - offset;
                if (headerLength > 0 && rawOutput[newlineIndex - 1] == (byte)'\r')
                {
                    headerLength--;
                }

                var headerLine = Encoding.UTF8.GetString(rawOutput, offset, headerLength);
                offset = newlineIndex + 1;

                if (!TryParseObjectSize(headerLine, out var size))
                {
                    results[key] = null;
                    continue;
                }

                if (size < 0 || offset > rawOutput.Length - size)
                {
                    results[key] = null;
                    break;
                }

                var data = new byte[size];
                Buffer.BlockCopy(rawOutput, offset, data, 0, size);
                results[key] = data;

                offset += size;
                // Consume trailing LF separator emitted by git cat-file --batch after each object payload.
                if (offset < rawOutput.Length && rawOutput[offset] == (byte)'\n')
                {
                    offset++;
                }
            }

            return results;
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
            if (lastSpace <= 0 || lastSpace + 1 >= headerLine.Length)
            {
                return false;
            }

            var firstSpace = headerLine.IndexOf(' ');
            if (firstSpace <= 0 || firstSpace == lastSpace)
            {
                return false;
            }

            var sizeStr = headerLine.Substring(lastSpace + 1);
            return int.TryParse(sizeStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out size) && size >= 0;
        }
    }
}
