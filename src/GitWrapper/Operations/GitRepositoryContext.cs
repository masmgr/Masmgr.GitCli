using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Credentials;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Models;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    internal sealed class GitRepositoryContext
    {
        public string WorkingDirectory { get; }

        public IGitCommandExecutor Executor { get; }

        public GitCredentials? DefaultCredentials { get; }

        public GitRepositoryContext(
            string workingDirectory,
            IGitCommandExecutor executor,
            GitCredentials? defaultCredentials)
        {
            WorkingDirectory = Guard.NotNull(workingDirectory, nameof(workingDirectory));
            Executor = Guard.NotNull(executor, nameof(executor));
            DefaultCredentials = defaultCredentials;
        }

        public Task<GitCommandResult> RunAsync(
            IReadOnlyList<string> arguments,
            string? standardInput = null,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            IProgress<GitProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var request = new GitCommandRequest(
                arguments,
                WorkingDirectory,
                standardInput,
                environmentVariables,
                credentials ?? DefaultCredentials,
                throwOnNonZeroExitCode,
                progress: progress);

            return Executor.ExecuteAsync(request, cancellationToken);
        }

        public Task<GitBinaryCommandResult> RunBinaryAsync(
            IReadOnlyList<string> arguments,
            string? standardInput = null,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            CancellationToken cancellationToken = default)
        {
            var request = new GitCommandRequest(
                arguments,
                WorkingDirectory,
                standardInput,
                environmentVariables,
                credentials ?? DefaultCredentials,
                throwOnNonZeroExitCode);

            return Executor.ExecuteBinaryAsync(request, cancellationToken);
        }

        public Task<GitCommandResult> RunToStreamAsync(
            IReadOnlyList<string> arguments,
            Stream destination,
            bool throwOnNonZeroExitCode = true,
            CancellationToken cancellationToken = default)
        {
            var request = new GitCommandRequest(
                arguments,
                WorkingDirectory,
                credentials: DefaultCredentials,
                throwOnNonZeroExitCode: throwOnNonZeroExitCode);

            return Executor.ExecuteToStreamAsync(request, destination, cancellationToken);
        }

        public IAsyncEnumerable<string> StreamLinesAsync(
            IReadOnlyList<string> arguments,
            bool throwOnNonZeroExitCode = true,
            CancellationToken cancellationToken = default)
        {
            var request = new GitCommandRequest(
                arguments,
                WorkingDirectory,
                credentials: DefaultCredentials,
                throwOnNonZeroExitCode: throwOnNonZeroExitCode);

            return Executor.StreamLinesAsync(request, cancellationToken);
        }

        public static GitException CreateClassifiedException(GitCommandResult result, IReadOnlyList<string> arguments)
        {
            return GitExceptionClassifier.Classify(
                result.ExitCode,
                GitCommandSanitizer.SanitizeText(result.StandardOutput),
                GitCommandSanitizer.SanitizeText(result.StandardError),
                GitCommandSanitizer.FormatCommandForDisplay(arguments));
        }

        public static GitException CreateClassifiedException(GitBinaryCommandResult result, IReadOnlyList<string> arguments)
        {
            return GitExceptionClassifier.Classify(
                result.ExitCode,
                string.Empty,
                GitCommandSanitizer.SanitizeText(result.StandardError),
                GitCommandSanitizer.FormatCommandForDisplay(arguments));
        }

        public static void AppendFastForwardStrategy(List<string> args, FastForwardStrategy strategy)
        {
            switch (strategy)
            {
                case FastForwardStrategy.FastForwardOnly:
                    args.Add("--ff-only");
                    break;
                case FastForwardStrategy.NoFastForward:
                    args.Add("--no-ff");
                    break;
            }
        }

        public static Dictionary<string, string?> BuildSignatureEnv(Signature? author, Signature? committer)
        {
            var env = new Dictionary<string, string?>(StringComparer.Ordinal);
            if (author != null)
            {
                env["GIT_AUTHOR_NAME"] = author.Name;
                env["GIT_AUTHOR_EMAIL"] = author.Email;
                env["GIT_AUTHOR_DATE"] = author.When.ToString("O");
            }

            if (committer != null)
            {
                env["GIT_COMMITTER_NAME"] = committer.Name;
                env["GIT_COMMITTER_EMAIL"] = committer.Email;
                env["GIT_COMMITTER_DATE"] = committer.When.ToString("O");
            }

            return env;
        }
    }
}
