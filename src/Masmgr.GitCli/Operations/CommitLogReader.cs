using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    internal static class CommitLogReader
    {
        internal static Task<string> ReadAsync(GitRepositoryContext context, LogOptions? options,
            string format, CancellationToken cancellationToken) =>
            ExecuteAsync(context, options ?? new LogOptions(), format, null, cancellationToken);

        internal static async Task<IReadOnlyList<Commit>> ReadFileHistoryAsync(
            GitRepositoryContext context, string filePath, CancellationToken cancellationToken)
        {
            var options = new LogOptions { PathSpec = new[] { filePath } };
            var output = await ExecuteAsync(context, options, LogParser.WireFormat, null, cancellationToken,
                literalPaths: true).ConfigureAwait(false);
            return LogParser.ParseWire(output);
        }

        private static async Task<string> ExecuteAsync(GitRepositoryContext context, LogOptions options,
            string format, CommitRecordStream? records, CancellationToken token, bool literalPaths = false)
        {
            var args = BuildLogArgs(options, format);
            var useDefaultHead = !TryAppendRevisionRange(args, options);
            var paths = options.PathSpec == null ? null : Guard.PathSpecs(options.PathSpec, nameof(options.PathSpec));
            if (literalPaths)
            {
                args.Insert(0, "--literal-pathspecs");
            }

            using var lease = await context.AcquireReadAsync(token).ConfigureAwait(false);
            var locked = lease.Context;
            if (useDefaultHead)
            {
                // Resolve before starting the log so a stream can never publish a same-named ref's history.
                var tip = await RevisionResolver.ResolveHeadTipAsync(locked, token).ConfigureAwait(false);
                if (tip == null)
                {
                    return string.Empty;
                }
                args.Add(tip.Sha + "^{commit}");
            }
            args.Add("--");
            if (paths != null)
            {
                args.AddRange(paths);
            }

            var result = records == null
                ? await locked.QueryAsync(args, throwOnNonZeroExitCode: false, cancellationToken: token).ConfigureAwait(false)
                : await locked.ReadToStreamAsync(args, records, throwOnNonZeroExitCode: false, cancellationToken: token).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }
            records?.EnsureComplete();
            return result.StandardOutput;
        }

        private static List<string> BuildLogArgs(LogOptions options, string formatString)
        {
            Guard.NonNegative(options.MaxCount, nameof(options.MaxCount));
            Guard.NonNegative(options.Skip, nameof(options.Skip));
            var args = new List<string> { "log", "--no-show-signature", "--format=" + formatString, "-z" };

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

            if (options.AuthorPattern != null)
            {
                args.Add("--author=" + Guard.NotNullOrWhiteSpace(options.AuthorPattern, nameof(options.AuthorPattern)));
            }

            return args;
        }

        private static bool TryAppendRevisionRange(List<string> args, LogOptions options)
        {
            var include = Guard.OptionalOperand(options.IncludeReachableFrom, nameof(options.IncludeReachableFrom));
            var exclude = Guard.OptionalOperand(options.ExcludeReachableFrom, nameof(options.ExcludeReachableFrom));
            if (exclude != null && include != null)
            {
                args.Add($"{exclude}..{include}");
            }
            else if (include != null)
            {
                args.Add(include);
            }
            else if (exclude != null)
            {
                args.Add("^" + exclude);
                args.Add("HEAD");
            }
            else
            {
                return false;
            }
            return true;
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
            using var records = new CommitRecordStream(publish, token);
            await ExecuteAsync(context, options ?? new LogOptions(), LogParser.WireFormat, records, token).ConfigureAwait(false);
        }
    }
}
