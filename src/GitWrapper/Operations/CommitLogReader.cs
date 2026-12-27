using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    internal static class CommitLogReader
    {
        internal static Task<string> ReadAsync(GitRepositoryContext context, LogOptions? options,
            string format, CancellationToken cancellationToken) =>
            ExecuteAsync(context, options ?? new LogOptions(), format, null, cancellationToken);

        private static async Task<string> ExecuteAsync(GitRepositoryContext context, LogOptions options,
            string format, CommitRecordStream? records, CancellationToken token)
        {
            var useDefaultHead = options.IncludeReachableFrom == null && options.ExcludeReachableFrom == null;
            var args = BuildLogArgs(options, format);
            using var lease = await context.AcquireReadAsync(token).ConfigureAwait(false);
            var locked = lease.Context;
            var result = records == null
                ? await locked.QueryAsync(args, throwOnNonZeroExitCode: false, cancellationToken: token).ConfigureAwait(false)
                : await locked.ReadToStreamAsync(args, records, throwOnNonZeroExitCode: false, cancellationToken: token).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                records?.EnsureComplete();
                return result.StandardOutput;
            }

            // Never reinterpret a bad explicit revision or a failure after partial output as empty history.
            if (useDefaultHead && records?.HasOutput != true && IsUnbornDiagnostic(result) &&
                await RevisionResolver.IsUnbornHeadAsync(locked, token).ConfigureAwait(false))
            {
                return string.Empty;
            }

            throw GitRepositoryContext.CreateClassifiedException(result, args);
        }

        private static bool IsUnbornDiagnostic(GitCommandResult result)
        {
            var message = result.StandardError.TrimEnd(ParserPrimitives.LineSeparators);
            return result.ExitCode == GitException.FatalExitCode && result.StandardOutput.Length == 0 &&
                message.IndexOfAny(ParserPrimitives.LineSeparators) < 0 &&
                message.StartsWith("fatal: your current branch '", StringComparison.Ordinal) &&
                message.EndsWith("' does not have any commits yet", StringComparison.Ordinal);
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

            if (options.AuthorPattern != null)
            {
                args.Add("--author=" + Guard.NotNullOrWhiteSpace(options.AuthorPattern, nameof(options.AuthorPattern)));
            }

            AppendRevisionRange(args, options);

            args.Add("--");
            if (options.PathSpec != null)
            {
                args.AddRange(Guard.PathSpecs(options.PathSpec, nameof(options.PathSpec)));
            }

            return args;
        }

        private static void AppendRevisionRange(List<string> args, LogOptions options)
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
