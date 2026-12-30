using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    internal static class BlameOperations
    {
        internal static async Task<IReadOnlyList<BlameLine>> BlameAsync(
            GitRepositoryContext context,
            string filePath,
            BlameOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.FilePath(filePath, nameof(filePath));

            options ??= new BlameOptions();
            var args = new List<string> { "blame", "--line-porcelain", "--no-textconv" };

            if (options.IgnoreWhitespace)
            {
                args.Add("-w");
            }

            Guard.Positive(options.StartLine, nameof(options.StartLine));
            Guard.Positive(options.EndLine, nameof(options.EndLine));
            if (options.EndLine < options.StartLine)
            {
                throw new ArgumentOutOfRangeException(nameof(options), options.EndLine, "End line cannot precede start line.");
            }

            if (options.StartLine.HasValue || options.EndLine.HasValue)
            {
                var start = (options.StartLine ?? 1).ToString(CultureInfo.InvariantCulture);
                var end = options.EndLine.HasValue
                    ? options.EndLine.Value.ToString(CultureInfo.InvariantCulture)
                    : string.Empty;
                args.Add($"-L{start},{end}");
            }

            if (options.RevisionSpec != null)
            {
                args.Add(Guard.Operand(options.RevisionSpec, nameof(options.RevisionSpec)));
            }

            args.Add("--");
            args.Add(filePath.Replace('\\', '/'));

            if (options.ContentEncoding is { } encoding)
            {
                var output = await context.DecodeOutputAsync(args, bytes => BlameParser.Decode(bytes, encoding),
                    cancellationToken).ConfigureAwait(false);
                return BlameParser.Parse(output);
            }

            var result = await context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return BlameParser.Parse(result.StandardOutput);
        }
    }
}
