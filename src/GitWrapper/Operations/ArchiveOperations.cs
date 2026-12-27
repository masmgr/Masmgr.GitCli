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
        internal static async Task ExportAsync(GitRepositoryContext context, string revisionSpec, string outputFilePath,
            ArchiveOptions? options, CancellationToken cancellationToken)
        {
            Guard.Operand(revisionSpec, nameof(revisionSpec), "Revision spec cannot be empty.");
            Guard.FilePath(outputFilePath, nameof(outputFilePath));

            var fullOutputPath = Path.GetFullPath(outputFilePath);
            var args = BuildArguments(revisionSpec, fullOutputPath, options ?? new ArchiveOptions());

            // The output can be inside the worktree. Coordinate directory creation and
            // the entire write with other repository operations, including readers.
            using var lease = await context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var parentDir = Path.GetDirectoryName(fullOutputPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            await lease.Context.RunExclusiveAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        private static List<string> BuildArguments(string revisionSpec, string fullOutputPath, ArchiveOptions options)
        {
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

            if (options.Prefix != null)
            {
                args.Add("--prefix=" + Guard.NotNullOrWhiteSpace(options.Prefix, nameof(options.Prefix)));
            }

            args.Add(revisionSpec);

            if (options.PathSpec != null)
            {
                args.Add("--");
                foreach (var path in Guard.PathSpecs(options.PathSpec, nameof(options.PathSpec)))
                {
                    args.Add(Guard.FilePath(RepositoryPaths.NormalizeTreePath(path), nameof(options.PathSpec)));
                }
            }

            return args;
        }
    }
}
