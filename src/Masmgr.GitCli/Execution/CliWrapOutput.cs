using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using CliWrap.EventStream;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Execution
{
    internal static class CliWrapOutput
    {
        internal static async Task<GitCommandResult> CaptureAsync(
            Command command,
            PipeTarget? target,
            IProgress<GitProgress>? progress,
            CancellationToken forceToken, CancellationToken cancellationToken)
        {
            if (target == null && progress == null)
            {
                var encoding = GitCommandInvocation.Utf8NoBom;
                var buffered = await command.ExecuteBufferedAsync(encoding, encoding, forceToken, cancellationToken).ConfigureAwait(false);
                return new GitCommandResult(buffered.ExitCode, buffered.StandardOutput, buffered.StandardError, buffered.RunTime);
            }

            // Only text requests without a destination need a stdout buffer.
            var stdoutBuilder = target == null ? new StringBuilder() : null;
            var stderrBuilder = new StringBuilder();

            var configured = command
                .WithStandardOutputPipe(target ?? PipeTarget.ToStringBuilder(stdoutBuilder!, GitCommandInvocation.Utf8NoBom))
                .WithStandardErrorPipe(BuildStderrPipe(stderrBuilder, progress));

            var execResult = await configured.ExecuteAsync(forceToken, cancellationToken).ConfigureAwait(false);
            return new GitCommandResult(
                execResult.ExitCode,
                stdoutBuilder?.ToString() ?? string.Empty,
                stderrBuilder.ToString(),
                execResult.RunTime);
        }

        internal static async IAsyncEnumerable<string> StreamLinesAsync(
            CliWrapGitCommandExecutor executor,
            GitCommandRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using var invocation = await GitCommandInvocation.CreateAsync(executor, request, cancellationToken).ConfigureAwait(false);
            var stderr = request.ThrowOnNonZeroExitCode ? new StringBuilder() : null;
            var sw = Stopwatch.StartNew();
            var exitCode = 0;
            var encoding = GitCommandInvocation.Utf8NoBom;
            var events = invocation.Command.ListenAsync(encoding, encoding, invocation.ForceToken, invocation.Token).GetAsyncEnumerator(CancellationToken.None);
            await using var scope = events.ConfigureAwait(false);
            while (true)
            {
                try
                {
                    if (!await events.MoveNextAsync().ConfigureAwait(false))
                    {
                        break;
                    }
                }
                catch (Win32Exception ex)
                {
                    throw executor.StartFailure(ex);
                }
                catch (OperationCanceledException) when (invocation.TimedOut)
                {
                    throw invocation.CreateTimeoutException();
                }

                var cmdEvent = events.Current;
                switch (cmdEvent)
                {
                    case StandardOutputCommandEvent stdOut:
                        yield return stdOut.Text;
                        break;
                    case StandardErrorCommandEvent stdErr:
                        stderr?.AppendLine(stdErr.Text);
                        break;
                    case ExitedCommandEvent exited:
                        exitCode = exited.ExitCode;
                        break;
                }
            }

            sw.Stop();
            executor.Complete(request, new GitCommandResult(exitCode, string.Empty, stderr?.ToString() ?? string.Empty, sw.Elapsed));
        }

        private static PipeTarget BuildStderrPipe(StringBuilder stderrBuilder, IProgress<GitProgress>? progress)
        {
            if (progress == null)
            {
                return PipeTarget.ToStringBuilder(stderrBuilder, GitCommandInvocation.Utf8NoBom);
            }

            // Use a single ToDelegate target instead of PipeTarget.Merge to avoid CliWrap SimplexStream.Flush() NotSupportedException on net48.
            return PipeTarget.ToDelegate(line =>
            {
                stderrBuilder.AppendLine(line);
                if (GitProgressParser.TryParse(line, out var parsed) && parsed != null)
                {
                    progress.Report(parsed);
                }
            }, GitCommandInvocation.Utf8NoBom);
        }
    }
}
