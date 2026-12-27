using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Masmgr.GitCli.Execution
{
    /// <summary>
    /// Abstraction for executing Git CLI commands.
    /// </summary>
    /// <remarks>Apply the request's environment overrides to the child process in every output mode.
    /// Remove inherited variables whose requested value is null.</remarks>
    public interface IGitCommandExecutor
    {
        /// <summary>
        /// Executes a Git command and captures UTF-8 text output.
        /// </summary>
        /// <param name="request">The command invocation parameters.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The buffered text command result.</returns>
        Task<GitCommandResult> ExecuteAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Executes a Git command and captures raw binary standard output.
        /// </summary>
        /// <param name="request">The command invocation parameters.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The raw binary command result.</returns>
        /// <remarks>Keep the output stable until the consuming repository operation finishes reading it.
        /// Supply independent buffers for overlapping reads, including calls from other repositories.</remarks>
        Task<GitBinaryCommandResult> ExecuteBinaryAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Executes a Git command and pipes raw standard output bytes directly into <paramref name="standardOutputDestination"/>
        /// without buffering the entire payload in memory.
        /// </summary>
        /// <param name="request">The command invocation parameters.</param>
        /// <param name="standardOutputDestination">The writable destination stream.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A result containing exit code, stderr, and duration (StandardOutput is empty).</returns>
        Task<GitCommandResult> ExecuteToStreamAsync(
            GitCommandRequest request,
            Stream standardOutputDestination,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Executes a Git command and streams UTF-8 standard output lines asynchronously as they are produced.
        /// </summary>
        /// <param name="request">The command invocation parameters.</param>
        /// <param name="cancellationToken">A token to cancel enumeration and terminate the Git process.</param>
        /// <returns>An asynchronous sequence of standard output lines.</returns>
        IAsyncEnumerable<string> StreamLinesAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default);
    }
}
