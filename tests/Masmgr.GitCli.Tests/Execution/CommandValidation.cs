using System;
using System.Threading.Tasks;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    internal static class CommandValidation
    {
        internal const string InvalidArgument = "sample.txt\0other";

        internal static void AssertRejected<TException>(Action<GitRepository> execute) where TException : ArgumentException
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            Assert.Throws<TException>(() => execute(repo));
            Assert.Empty(recorder.Requests);
        }

        internal static async Task AssertRejectedAsync<TException>(Func<GitRepository, Task> execute, string? parameter = null)
            where TException : ArgumentException
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor();
            var repo = recorder.CreateRepository(temp.Path);

            var error = await Assert.ThrowsAsync<TException>(() => execute(repo));
            if (parameter != null)
            {
                Assert.Equal(parameter, error.ParamName);
            }
            Assert.Empty(recorder.Requests);
        }
    }
}
