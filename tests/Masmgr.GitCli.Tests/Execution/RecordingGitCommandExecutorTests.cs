using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class RecordingGitCommandExecutorTests
    {
        [Fact]
        public async Task ThrowOnNonZeroExitCode_ClassifiesFailuresAcrossOutputModes()
        {
            var recorder = new RecordingGitCommandExecutor(128, "partial", "fatal: not a git repository");
            var request = new GitCommandRequest(new[] { "status" });
            await Assert.ThrowsAsync<Exceptions.RepositoryNotFoundException>(() => recorder.ExecuteAsync(request));
            await Assert.ThrowsAsync<Exceptions.RepositoryNotFoundException>(() => recorder.ExecuteBinaryAsync(request));

            using var destination = new MemoryStream();
            await Assert.ThrowsAsync<Exceptions.RepositoryNotFoundException>(() => recorder.ExecuteToStreamAsync(request, destination));
            Assert.Equal(Encoding.UTF8.GetBytes("partial"), destination.ToArray());
            await using var lines = recorder.StreamLinesAsync(request).GetAsyncEnumerator();
            Assert.True(await lines.MoveNextAsync());
            Assert.Equal("partial", lines.Current);
            await Assert.ThrowsAsync<Exceptions.RepositoryNotFoundException>(() => lines.MoveNextAsync().AsTask());
            Assert.Equal(4, recorder.Requests.Count);
        }

        [Fact]
        public async Task Stage_PropagatesRecordedFailure()
        {
            using var temp = new Integration.TempDirectory();
            var recorder = new RecordingGitCommandExecutor(128, stderr: "fatal: cannot create index.lock");
            var repo = recorder.CreateRepository(temp.Path);
            await Assert.ThrowsAsync<Exceptions.LockedFileException>(() => repo.StageAsync("file"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OutputModes_UseTheSameResponsePriority(bool useCallback)
        {
            var recorder = new RecordingGitCommandExecutor(stdout: "fallback");
            var request = new GitCommandRequest(new[] { "--literal-pathspecs", "log" }, throwOnNonZeroExitCode: false);
            var command = new GitCommandResult(1, "first\r\n\n日本語", "command", TimeSpan.FromSeconds(1));
            var callback = new GitCommandResult(2, "next\n\n行\n", "callback", TimeSpan.FromSeconds(2));
            recorder.CommandResults["log"] = command;
            recorder.Respond = _ => useCallback ? callback : null;
            var expected = useCallback ? callback : command;

            Assert.Same(expected, await recorder.ExecuteAsync(request));
            var bytes = Encoding.UTF8.GetBytes(expected.StandardOutput);
            var binary = await recorder.ExecuteBinaryAsync(request);
            Assert.Equal(bytes, binary.StandardOutput);
            Assert.Equal(expected.ExitCode, binary.ExitCode);
            Assert.Equal(expected.StandardError, binary.StandardError);
            Assert.Equal(expected.Duration, binary.Duration);

            using var destination = new MemoryStream();
            var streamed = await recorder.ExecuteToStreamAsync(request, destination);
            Assert.Equal(bytes, destination.ToArray());
            Assert.Empty(streamed.StandardOutput);
            Assert.Equal(expected.ExitCode, streamed.ExitCode);
            Assert.Equal(expected.StandardError, streamed.StandardError);
            Assert.Equal(expected.Duration, streamed.Duration);

            var lines = new List<string>();
            await foreach (var line in recorder.StreamLinesAsync(request))
            {
                lines.Add(line);
            }
            Assert.Equal(useCallback ? new[] { "next", "", "行" } : new[] { "first", "", "日本語" }, lines);
            Assert.Equal(4, recorder.Requests.Count);
        }

        [Fact]
        public async Task BinaryOutput_IsScopedToOneCommandAndPreservesRawBytes()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: "fallback");
            var raw = new byte[] { 0, 255, 128, 10 };
            recorder.BinaryOutputs["cat-file"] = raw;
            var request = new GitCommandRequest(new[] { "cat-file" });
            Assert.Equal(raw, (await recorder.ExecuteBinaryAsync(request)).StandardOutput);
            using var destination = new MemoryStream();
            await recorder.ExecuteToStreamAsync(request, destination);
            Assert.Equal(raw, destination.ToArray());

            var previous = recorder.TakeRequests();
            var other = new GitCommandRequest(new[] { "log" });
            Assert.Equal(Encoding.UTF8.GetBytes("fallback"), (await recorder.ExecuteBinaryAsync(other)).StandardOutput);
            Assert.Same(other, Assert.Single(recorder.Requests));
            Assert.Equal(new[] { request, request }, previous);
        }

        [Fact]
        public async Task StreamLines_StopsWhenCancelledBetweenLines()
        {
            var recorder = new RecordingGitCommandExecutor(stdout: "first\nsecond");
            using var stop = new CancellationTokenSource();
            var request = new GitCommandRequest(new[] { "log" });
            await using var lines = recorder.StreamLinesAsync(request).GetAsyncEnumerator(stop.Token);
            Assert.True(await lines.MoveNextAsync());
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lines.MoveNextAsync().AsTask());
        }
    }
}
