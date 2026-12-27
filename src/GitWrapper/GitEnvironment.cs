using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Operations;
using GitWrapper.Options;

namespace GitWrapper
{
    /// <summary>Checks the Git CLI installation without opening a repository.</summary>
    public static class GitEnvironment
    {
        private static readonly string[] VersionArgs = { "--version" };

        /// <summary>Gets the minimum Git version required for core operations.</summary>
        public static Version MinimumSupportedVersion { get; } = new Version(2, 23);

        /// <summary>Runs Git once to identify its executable and version, including unsupported versions.</summary>
        /// <exception cref="GitNotFoundException">Git could not be located or started.</exception>
        /// <exception cref="GitException">The version command failed.</exception>
        /// <exception cref="FormatException">The command did not return a recognizable Git version.</exception>
        /// <exception cref="TimeoutException">The configured command timeout elapsed.</exception>
        public static async Task<GitEnvironmentInfo> GetInfoAsync(
            GitRepositoryOptions? options = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var executor = GitRepository.CreateExecutor(options);
            var path = executor is CliWrapGitCommandExecutor cli ? Path.GetFullPath(cli.GitExecutablePath) : null;
            var version = await ReadVersionAsync(executor, null, cancellationToken).ConfigureAwait(false);
            return new GitEnvironmentInfo(path, version);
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

        internal static async Task<Version> ReadVersionAsync(
            IGitCommandExecutor executor, string? workingDirectory, CancellationToken cancellationToken)
        {
            var request = new GitCommandRequest(VersionArgs, workingDirectory, throwOnNonZeroExitCode: false);
            var result = await executor.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, VersionArgs);
            }

            return ParseVersion(result.StandardOutput) ?? throw new FormatException("Unrecognized Git version.");
        }

        internal static Version? ParseVersion(string output)
        {
            const string prefix = "git version ";
            if (!output.StartsWith(prefix, StringComparison.Ordinal))
            {
                return null;
            }
            int end = prefix.Length;
            int dots = 0;
            while (end < output.Length)
            {
                char c = output[end];
                if (c == '.' && dots < 2)
                {
                    dots++;
                }
                else if (c < '0' || c > '9')
                {
                    break;
                }
                end++;
            }
            return Version.TryParse(output.Substring(prefix.Length, end - prefix.Length), out var version) ? version : null;
        }
    }
}
