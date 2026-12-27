using System;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Operations;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli
{
    /// <summary>Checks the Git CLI installation without opening a repository.</summary>
    public static class GitEnvironment
    {
        /// <summary>Gets the minimum Git version required for core operations.</summary>
        public static Version MinimumSupportedVersion => GitEnvironmentInfo.MinimumSupportedVersion;

        /// <summary>Runs Git once to identify its executable and version, including unsupported versions.</summary>
        /// <exception cref="GitNotFoundException">Git could not be located or started.</exception>
        /// <exception cref="GitException">The version command failed.</exception>
        /// <exception cref="FormatException">The command did not return a recognizable Git version.</exception>
        /// <exception cref="TimeoutException">The configured command timeout elapsed.</exception>
        public static async Task<GitEnvironmentInfo> GetInfoAsync(
            GitRepositoryOptions? options = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var executor = GitExecutorFactory.Create(options);
            var request = new GitCommandRequest(GitVersionCommand.Arguments, throwOnNonZeroExitCode: false);
            var result = await executor.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
            return new GitEnvironmentInfo(GitExecutorFactory.GetExecutablePath(executor), GitVersionCommand.ReadVersion(result));
        }

        /// <summary>Synchronous wrapper for <see cref="GetInfoAsync"/>.</summary>
        public static GitEnvironmentInfo GetInfo(GitRepositoryOptions? options = null) =>
            SyncRunner.Run(() => GetInfoAsync(options));

        /// <summary>Returns whether Git reports a recognizable version, even if too old. Caller cancellation propagates.</summary>
        public static async Task<bool> IsAvailableAsync(
            GitRepositoryOptions? options = null, CancellationToken cancellationToken = default)
        {
            try
            {
                await GetInfoAsync(options, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex) when (ex is GitException || ex is FormatException || ex is TimeoutException)
            {
                return false;
            }
        }

        /// <summary>Synchronous wrapper for <see cref="IsAvailableAsync"/>.</summary>
        public static bool IsAvailable(GitRepositoryOptions? options = null) =>
            SyncRunner.Run(() => IsAvailableAsync(options));
    }
}
