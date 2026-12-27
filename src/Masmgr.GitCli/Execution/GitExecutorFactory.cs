using System.IO;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Execution
{
    internal static class GitExecutorFactory
    {
        internal static IGitCommandExecutor Create(GitRepositoryOptions? options) =>
            options?.CommandExecutor ??
            new CliWrapGitCommandExecutor(options?.GitExecutablePath, options?.DefaultTimeout, options?.CommandTracer);

        internal static string? GetExecutablePath(IGitCommandExecutor executor) =>
            executor is CliWrapGitCommandExecutor cli ? Path.GetFullPath(cli.GitExecutablePath) : null;
    }
}
