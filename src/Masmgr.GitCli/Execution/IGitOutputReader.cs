using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Masmgr.GitCli.Execution
{
    // Optional pull-based access to stdout. The stream is valid only during the callback.
    internal interface IGitOutputReader
    {
        Task ReadOutputAsync(GitCommandRequest request, Func<Stream, CancellationToken, Task> read,
            CancellationToken cancellationToken);
    }
}
