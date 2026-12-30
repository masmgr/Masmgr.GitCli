using System;
using System.Collections.Generic;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Operations
{
    // A parent process such as a Git hook can select a different repository
    // even when the child process starts in the directory protected by our lease.
    internal static class RepositoryCommand
    {
        private static readonly Dictionary<string, string?> EnvironmentDefaults = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GIT_DIR"] = null,
            ["GIT_COMMON_DIR"] = null,
            ["GIT_WORK_TREE"] = null,
            ["GIT_IMPLICIT_WORK_TREE"] = null,
            ["GIT_INDEX_FILE"] = null,
            ["GIT_OBJECT_DIRECTORY"] = null,
            ["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = null,
            ["GIT_SHALLOW_FILE"] = null,
            ["GIT_GRAFT_FILE"] = null,
            ["GIT_PREFIX"] = null,
            ["GIT_CONFIG"] = null,
            // Select literal or pattern matching in the command, independent of the parent process.
            ["GIT_LITERAL_PATHSPECS"] = null,
            ["GIT_GLOB_PATHSPECS"] = null,
            ["GIT_NOGLOB_PATHSPECS"] = null,
            ["GIT_ICASE_PATHSPECS"] = null
        };

        internal static GitCommandRequest Create(
            IReadOnlyList<string> arguments,
            string? workingDirectory = null,
            string? standardInput = null,
            IReadOnlyDictionary<string, string?>? environmentVariables = null,
            GitCredentials? credentials = null,
            bool throwOnNonZeroExitCode = true,
            IProgress<GitProgress>? progress = null,
            RepositoryLocation? location = null,
            CredentialTarget? target = null)
        {
            var environment = EnvironmentDefaults;
            if (location != null || environmentVariables != null)
            {
                environment = new Dictionary<string, string?>(EnvironmentDefaults, StringComparer.Ordinal);
            }
            if (location != null)
            {
                environment["GIT_DIR"] = location.GitDirectory;
                environment["GIT_WORK_TREE"] = location.WorkTree;
            }
            if (environmentVariables != null)
            {
                foreach (var pair in environmentVariables)
                {
                    environment.Add(pair.Key, pair.Value);
                }
            }

            return new GitCommandRequest(target, arguments, workingDirectory, standardInput, environment,
                credentials, throwOnNonZeroExitCode, progress: progress);
        }
    }
}
