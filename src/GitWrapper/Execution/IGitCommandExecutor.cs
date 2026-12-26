using System.Threading;
using System.Threading.Tasks;

namespace GitWrapper.Execution
{
    /// <summary>
    /// Abstraction for executing Git CLI commands.
    /// </summary>
    public interface IGitCommandExecutor
    {
        Task<GitCommandResult> ExecuteAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default);

        Task<GitBinaryCommandResult> ExecuteBinaryAsync(
            GitCommandRequest request,
            CancellationToken cancellationToken = default);
    }
}
