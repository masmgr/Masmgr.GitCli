using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Credentials;
using GitWrapper.Execution;
using GitWrapper.Models;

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
            WorkingDirectory = workingDirectory ?? throw new ArgumentNullException(nameof(workingDirectory));
            Executor = executor ?? throw new ArgumentNullException(nameof(executor));
            DefaultCredentials = defaultCredentials;
        }

        public Task<GitCommandResult> RunAsync(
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

            return Executor.ExecuteAsync(request, cancellationToken);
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
