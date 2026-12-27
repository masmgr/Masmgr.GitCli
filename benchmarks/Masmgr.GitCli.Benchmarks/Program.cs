using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using LibGit2Sharp;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Tests.Integration;

namespace Masmgr.GitCli.Benchmarks
{
    internal static class Program
    {
        private static async Task Main(string[] args)
        {
#if NET48
            // Framework Process.StandardInput inherits the console preamble even for raw pipes.
            Console.InputEncoding = new System.Text.UTF8Encoding(false);
#endif
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            try
            {
                var runner = new BenchmarkRunner();
                var repo = GitRepository.Init(path, new InitOptions { InitialBranchName = "main" },
                    new GitRepositoryOptions { CommandTracer = runner.CountCommand });
                if (args.Length > 0 && args[0] == "--memory")
                {
                    LargeFileBenchmark.Run(repo, path, args);
                    return;
                }

                var files = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 1000;
                var history = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 1000;
                await BatchFixture.ImportAsync(path, files, history).ConfigureAwait(false);
                using var native = new Repository(path);
                Console.WriteLine(FormattableString.Invariant($"files={files} commits={history} bits={IntPtr.Size * 8}"));
                BatchBenchmark.Run(runner, repo, native, files, history);
            }
            finally
            {
                foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                Directory.Delete(path, true);
            }
        }
    }
}
