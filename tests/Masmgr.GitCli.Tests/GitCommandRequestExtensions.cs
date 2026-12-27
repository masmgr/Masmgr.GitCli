using System.Linq;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Tests
{
    internal static class GitCommandRequestExtensions
    {
        internal static bool IsCommand(this GitCommandRequest request, string name, string argument) =>
            request.CommandName() == name && request.Arguments.Contains(argument);

        // Skip global options emitted by Masmgr.GitCli. Standalone probes such as --version are commands.
        internal static string CommandName(this GitCommandRequest request)
        {
            var args = request.Arguments;
            if (args.Count == 0)
            {
                return string.Empty;
            }

            return args.Count > 1 && args[0] == "--literal-pathspecs" ? args[1] : args[0];
        }
    }
}
