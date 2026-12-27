using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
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

            return HasHistory(result, args) ? result.StandardOutput : string.Empty;
        }

        private static bool HasHistory(GitCommandResult result, IReadOnlyList<string> args)
        {
            if (result.IsSuccess)
            {
                return true;
            }
            if (result.StandardError.IndexOf("does not have any commits yet", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }
            throw GitRepositoryContext.CreateClassifiedException(result, args);
        }

        private static List<string> BuildLogArgs(LogOptions options, string formatString)
        {
            Guard.NonNegative(options.MaxCount, nameof(options.MaxCount));
            Guard.NonNegative(options.Skip, nameof(options.Skip));
            var args = new List<string> { "log", "--format=" + formatString, "-z" };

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
                args.AddRange(Guard.Paths(options.PathSpec, nameof(options.PathSpec)));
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

        internal static IAsyncEnumerable<Commit> StreamAsync(
            GitRepositoryContext context, LogOptions? options, CancellationToken cancellationToken) =>
            // A custom executor can write synchronously before returning its first task.
            // Start the producer independently so the consumer can accept its first record.
            CallbackStream.ReadAsync<Commit>((publish, stop) =>
                Task.Run(() => StreamCoreAsync(context, options, publish, stop), stop), cancellationToken);

        private static async Task StreamCoreAsync(GitRepositoryContext context, LogOptions? options,
            Func<Commit, CancellationToken, Task> publish, CancellationToken token)
        {
            var args = BuildLogArgs(options ?? new LogOptions(), LogParser.WireFormat);
            using var records = new CommitRecordStream(publish, token);
            var result = await context.ReadToStreamAsync(args, records, throwOnNonZeroExitCode: false,
                cancellationToken: token).ConfigureAwait(false);
            if (HasHistory(result, args))
            {
                records.EnsureComplete();
            }
        }
    }
}
