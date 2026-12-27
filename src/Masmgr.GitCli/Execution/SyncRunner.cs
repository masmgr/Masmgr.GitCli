using System;
using System.Threading;
using System.Threading.Tasks;

namespace Masmgr.GitCli.Execution
{
    /// <summary>
    /// Executes asynchronous operations synchronously without deadlocking under a
    /// .NET Framework 4.8 SynchronizationContext (WPF, WinForms, ASP.NET Classic).
    /// </summary>
    internal static class SyncRunner
    {
        public static T Run<T>(Func<Task<T>> asyncFunc)
        {
            if (SynchronizationContext.Current == null)
            {
                return asyncFunc().GetAwaiter().GetResult();
            }

            return Task.Run(asyncFunc).GetAwaiter().GetResult();
        }

        public static void Run(Func<Task> asyncFunc)
        {
            if (SynchronizationContext.Current == null)
            {
                asyncFunc().GetAwaiter().GetResult();
                return;
            }

            Task.Run(asyncFunc).GetAwaiter().GetResult();
        }
    }
}
