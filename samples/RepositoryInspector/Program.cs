using System;
using System.Threading.Tasks;
using Masmgr.GitCli;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Options;

namespace RepositoryInspector
{
    internal static class Program
    {
        private static async Task<int> Main(string[] args)
        {
            if (args.Length > 2)
            {
                Console.Error.WriteLine("Usage: RepositoryInspector [path [git-executable]]");
                return 2;
            }

            var options = new GitRepositoryOptions
            {
                GitExecutablePath = args.Length == 2 ? args[1] : null,
                DefaultTimeout = TimeSpan.FromSeconds(30)
            };
            try
            {
                var git = await GitEnvironment.GetInfoAsync(options).ConfigureAwait(false);
                Console.WriteLine($"Git {git.Version} ({git.ExecutablePath})");
                if (!git.IsSupported)
                {
                    Console.Error.WriteLine($"Git {GitEnvironment.MinimumSupportedVersion} or later is required.");
                    return 1;
                }

                if (args.Length > 0)
                {
                    var repo = await GitRepository.OpenFromAsync(args[0], options).ConfigureAwait(false);
                    await ShowRepositoryAsync(repo).ConfigureAwait(false);
                }

                return 0;
            }
            catch (Exception ex) when (ex is GitException || ex is FormatException || ex is TimeoutException)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        private static async Task ShowRepositoryAsync(GitRepository repo)
        {
            var info = await repo.GetInfoAsync().ConfigureAwait(false);
            var branch = await repo.GetCurrentBranchNameAsync().ConfigureAwait(false);
            Console.WriteLine($"Repository: {repo.WorkingDirectory}");
            Console.WriteLine($"Branch: {branch ?? "(detached)"}");
            if (info.IsHeadUnborn)
            {
                Console.WriteLine("No commits yet.");
            }
            else
            {
                foreach (var commit in await repo.Commits.GetRecentAsync(5).ConfigureAwait(false))
                {
                    Console.WriteLine($"{commit.Id.ShortSha} {commit.MessageShort}");
                }
            }

            if (info.IsBare)
            {
                Console.WriteLine("Bare repository, no working tree.");
                return;
            }

            var status = await repo.RetrieveStatusAsync(new StatusOptions { IncludeIgnored = false }).ConfigureAwait(false);
            Console.WriteLine(status.IsDirty ? "Pending changes" : "Clean working tree");
            foreach (var entry in status)
            {
                Console.WriteLine($"{entry.State}  {entry.FilePath}");
            }
        }
    }
}
