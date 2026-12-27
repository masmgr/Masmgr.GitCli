using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Internal;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    internal static class ArchiveOperations
    {
        internal static Task ExportAsync(GitRepositoryContext context, string revisionSpec, string outputFilePath,
            ArchiveOptions? options, CancellationToken cancellationToken)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            Guard.FilePath(outputFilePath, nameof(outputFilePath));

            var fullOutputPath = Path.GetFullPath(outputFilePath);
            options ??= new ArchiveOptions();
            var formatStr = options.Format switch
            {
                ArchiveFormat.Zip => "zip",
                ArchiveFormat.Tar => "tar",
                _ => throw new ArgumentOutOfRangeException(nameof(options), options.Format, "Invalid archive format.")
            };
            var args = new List<string>
            {
                "archive",
                "--format=" + formatStr,
                "--output=" + fullOutputPath
            };

            if (!string.IsNullOrWhiteSpace(options.Prefix))
            {
                args.Add("--prefix=" + Guard.Argument(options.Prefix, nameof(options.Prefix)));
            }

            args.Add(revisionSpec);

            if (options.PathSpec != null && options.PathSpec.Count > 0)
            {
                args.Add("--");
                foreach (var path in options.PathSpec)
                {
                    args.Add(RepositoryPaths.NormalizeTreePath(Guard.FilePath(path, nameof(options.PathSpec))));
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var parentDir = Path.GetDirectoryName(fullOutputPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            return context.QueryAsync(args, cancellationToken: cancellationToken);
        }
    }
}
