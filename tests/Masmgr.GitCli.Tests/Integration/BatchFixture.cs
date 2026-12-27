using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Tests.Integration
{
    internal static class BatchFixture
    {
        // Import everything in one process, with no checkout or per-file filesystem operations.
        internal static async Task ImportAsync(string path, int files, int commits)
        {
            const string commit = "commit refs/heads/main\ncommitter Test <test@example.org> 1700000000 +0000\ndata 4\ntest\n";
            var input = new StringBuilder();
            for (int i = 0; i < commits - 2; i++)
            {
                input.Append(commit).Append('\n');
            }
            input.Append(commit);
            for (int i = 0; i < files; i++)
            {
                var number = i.ToString("D8", CultureInfo.InvariantCulture);
                input.Append("M 100644 inline old").Append(number).Append("\ndata 8\n").Append(number).Append('\n');
            }
            input.Append('\n').Append(commit);
            for (int i = 0; i < files; i++)
            {
                var number = i.ToString("D8", CultureInfo.InvariantCulture);
                input.Append("R old").Append(number).Append(" new").Append(number).Append('\n');
            }
            input.Append("\ndone\n");
            await new CliWrapGitCommandExecutor().ExecuteAsync(new GitCommandRequest(
                new[] { "fast-import", "--quiet" }, path, input.ToString())).ConfigureAwait(false);
        }
    }
}
