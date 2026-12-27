using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal static class CommitLogReader
    {
        internal static async Task<string> ReadAsync(GitRepositoryContext context, LogOptions? options, string format, CancellationToken cancellationToken)
        {
            var args = BuildLogArgs(options ?? new LogOptions(), format);

            var result = await context.QueryAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            // An unborn repository has no commits yet; return empty list cleanly.
            if (!result.IsSuccess)
            {
                if (IsEmptyHistory(result.StandardError))
                {
                    return string.Empty;
                }

                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            return result.StandardOutput;
        }

        private static List<string> BuildLogArgs(
            LogOptions options,
            string? formatString = null,
            bool useNullDelimiter = true)
        {
            var args = new List<string>
            {
                "log",
                "--format=" + (formatString ?? LogParser.WireFormat)
            };

            if (useNullDelimiter)
            {
                args.Add("-z");
            }

            if (options.MaxCount.HasValue)
            {
                args.Add("--max-count=" + options.MaxCount.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (options.Skip.HasValue)
            {
                args.Add("--skip=" + options.Skip.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (options.FirstParentOnly)
            {
                args.Add("--first-parent");
            }

            if (options.Since.HasValue)
            {
                args.Add("--since=" + options.Since.Value.ToString("O"));
            }

            if (options.Until.HasValue)
            {
                args.Add("--until=" + options.Until.Value.ToString("O"));
            }

            if (!string.IsNullOrWhiteSpace(options.AuthorPattern))
            {
                args.Add("--author=" + options.AuthorPattern);
            }

            if (!string.IsNullOrWhiteSpace(options.IncludeReachableFrom))
            {
                Guard.Operand(options.IncludeReachableFrom, nameof(options.IncludeReachableFrom));
            }
            if (!string.IsNullOrWhiteSpace(options.ExcludeReachableFrom))
            {
                Guard.Operand(options.ExcludeReachableFrom, nameof(options.ExcludeReachableFrom));
            }
            AppendRevisionRange(args, options);

            args.Add("--");
            if (options.PathSpec != null && options.PathSpec.Count > 0)
            {
                args.AddRange(options.PathSpec);
            }

            return args;
        }

        private static void AppendRevisionRange(List<string> args, LogOptions options)
        {
            if (!string.IsNullOrWhiteSpace(options.ExcludeReachableFrom) &&
                !string.IsNullOrWhiteSpace(options.IncludeReachableFrom))
            {
                args.Add($"{options.ExcludeReachableFrom}..{options.IncludeReachableFrom}");
            }
            else if (!string.IsNullOrWhiteSpace(options.IncludeReachableFrom))
            {
                args.Add(options.IncludeReachableFrom!);
            }
            else if (!string.IsNullOrWhiteSpace(options.ExcludeReachableFrom))
            {
                args.Add("^" + options.ExcludeReachableFrom);
                args.Add("HEAD");
            }
        }

        internal static async IAsyncEnumerable<Commit> StreamAsync(
            GitRepositoryContext context,
            LogOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var args = BuildLogArgs(
                options ?? new LogOptions(),
                formatString: LogParser.WireFormat + "%n%x00",
                useNullDelimiter: false);

            var recordBuilder = new StringBuilder();
            var lines = context.StreamLinesAsync(args, cancellationToken: cancellationToken).GetAsyncEnumerator(cancellationToken);
            await using var scope = lines.ConfigureAwait(false);
            while (await MoveNextLogLineAsync(lines).ConfigureAwait(false))
            {
                var line = lines.Current;
                if (line == "\0")
                {
                    var commits = LogParser.ParseWire(recordBuilder.ToString());
                    recordBuilder.Clear();
                    if (commits.Count == 1)
                    {
                        yield return commits[0];
                    }
                }
                else
                {
                    if (recordBuilder.Length > 0)
                    {
                        recordBuilder.Append('\n');
                    }

                    recordBuilder.Append(line);
                }
            }
        }

        private static async Task<bool> MoveNextLogLineAsync(IAsyncEnumerator<string> lines)
        {
            try
            {
                return await lines.MoveNextAsync().ConfigureAwait(false);
            }
            catch (GitException ex) when (IsEmptyHistory(ex.StandardError))
            {
                return false;
            }
        }

        private static bool IsEmptyHistory(string stderr) =>
            stderr.IndexOf("does not have any commits yet", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
