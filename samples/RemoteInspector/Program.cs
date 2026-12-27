using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Options;

namespace RemoteInspector
{
    internal static class Program
    {
        private static async Task<int> Main(string[] args)
        {
            if (args.Length < 2 || args.Length > 3)
            {
                Console.Error.WriteLine("Usage: RemoteInspector <repository> <remote-name> [default|https|ssh]");
                return 2;
            }

            using var cancellation = new CancellationTokenSource();
            ConsoleCancelEventHandler stop = (_, e) =>
            {
                e.Cancel = true;
                cancellation.Cancel();
            };
            Console.CancelKeyPress += stop;
            try
            {
                var token = cancellation.Token;
                var options = new GitRepositoryOptions { DefaultTimeout = TimeSpan.FromSeconds(30) };
                var repo = await GitRepository.OpenFromAsync(args[0], options, token).ConfigureAwait(false);
                var remote = await repo.Remotes.GetAsync(args[1], token).ConfigureAwait(false);
                if (remote == null)
                {
                    Console.Error.WriteLine("No configured remote with that name. Check git remote.");
                    return 2;
                }

                var credentials = GetCredentials(args.Length == 3 ? args[2] : "default", remote.Url);
                var refs = await repo.Network.ListReferencesAsync(remote.Name, credentials, token).ConfigureAwait(false);
                foreach (var entry in refs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    Console.WriteLine($"{entry.Value.Sha}  {entry.Key}");
                }

                return 0;
            }
            catch (OperationCanceledException)
            {
                return 130;
            }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 2;
            }
            catch (Exception ex) when (ex is GitException || ex is TimeoutException || ex is IOException)
            {
                Console.Error.WriteLine($"{ex.GetType().Name}. Check the repository, remote and credentials.");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= stop;
            }
        }

        private static GitCredentials? GetCredentials(string mode, string url)
        {
            if (mode == "default")
            {
                return null;
            }

            if (mode == "https" && Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0)
            {
                return new UsernamePasswordCredentials(Required("MASMGR_GITCLI_USER"), Required("MASMGR_GITCLI_TOKEN"));
            }

            if (mode == "ssh" && url.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase))
            {
                var key = Required("MASMGR_GITCLI_SSH_KEY");
                if (!File.Exists(key) || !Path.IsPathRooted(key))
                {
                    throw new ArgumentException("Set MASMGR_GITCLI_SSH_KEY to an existing absolute key path.");
                }

                return new SshKeyCredentials(key);
            }

            throw new ArgumentException("Use default, https with a clean https:// URL, or ssh with an ssh:// URL.", nameof(mode));
        }

        private static string Required(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(value) ? throw new ArgumentException($"Set {name} before running.") : value!;
        }
    }
}
