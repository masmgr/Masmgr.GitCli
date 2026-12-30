using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Options;
using Xunit;

namespace Masmgr.GitCli.Tests.Integration
{
    public class RecursiveCloneTests
    {
        [Fact]
        public async Task RecursiveClone_AuthenticatesParentButNotSubmoduleOnDifferentPort()
        {
            using var source = new TempDirectory();
            using var destination = new TempDirectory();
            var repo = await TempDirectory.CreateInitializedRepoAsync(source.Path);
            var first = await repo.CommitAsync("base", options: new CommitOptions { AllowEmptyCommit = true });
            using var parent = new GitHttpServer();
            using var child = new GitHttpServer();
            File.WriteAllText(Path.Combine(source.Path, ".gitmodules"),
                $"[submodule \"lib\"]\n\tpath = lib\n\turl = {child.Url}\n");
            await repo.StageAsync(".gitmodules");
            await repo.ExecuteRawAsync(new[] { "update-index", "--add", "--cacheinfo", "160000", first.Sha, "lib" });
            await repo.CommitAsync("add module");
            await repo.ExecuteRawAsync(new[] { "update-server-info" });
            parent.Publish(Path.Combine(source.Path, ".git"));

            var serving = Task.WhenAll(parent.ServeAsync(), child.ServeAsync());
            try
            {
                var options = new CloneOptions
                {
                    Credentials = new UsernamePasswordCredentials("alice", "test-only"),
                    RecurseSubmodules = true
                };
                var settings = new GitRepositoryOptions { DefaultTimeout = TimeSpan.FromSeconds(30) };
                await Assert.ThrowsAnyAsync<GitException>(() =>
                    GitRepository.CloneAsync(parent.Url, destination.Path, options, settings));
            }
            finally
            {
                parent.Stop();
                child.Stop();
                await serving;
            }

            Assert.True(parent.Challenged);
            Assert.True(parent.Authenticated);
            Assert.True(File.Exists(Path.Combine(destination.Path, ".gitmodules")));
            Assert.True(child.Challenged);
            Assert.False(child.ReceivedAuthorization);
        }

        [Fact]
        public async Task LookupAndHttpTransfer_ShareOneDeadline()
        {
            using var temp = new TempDirectory();
            using var server = new GitHttpServer();
            var repo = await GitRepository.InitAsync(temp.Path);
            await repo.Config.SetAsync("remote.origin.url", server.Url);
            var transfer = new Stopwatch();
            var executor = new CliWrapGitCommandExecutor(commandTracer: trace =>
            {
                if (trace.Command.Contains("--get-url"))
                {
                    // Leave eight seconds for authentication and a wide gap between a shared and a reset deadline.
                    System.Threading.Thread.Sleep(TimeSpan.FromSeconds(12));
                    transfer.Start();
                }
            });
            var request = new GitCommandRequest(new[] { "ls-remote", "--sort=refname", "--", "origin" },
                temp.Path, credentials: new UsernamePasswordCredentials("alice", "test-only"),
                timeout: TimeSpan.FromSeconds(20)).WithCredentialTarget("origin");

            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var serving = server.ServeAsync(release.Task);
            try
            {
                await Assert.ThrowsAsync<TimeoutException>(() => executor.ExecuteAsync(request));
                transfer.Stop();
            }
            finally
            {
                server.Stop();
                release.TrySetResult(true);
                await serving;
            }

            Assert.True(transfer.Elapsed > TimeSpan.Zero);
            Assert.True(server.Authenticated);
            // Windows may take several seconds to reap Git and its HTTP helper after cancellation.
            Assert.True(transfer.Elapsed < TimeSpan.FromSeconds(18), $"Transfer took {transfer.Elapsed}.");
        }

        // Serve only a snapshot of the files required by Git's dumb HTTP transport.
        private sealed class GitHttpServer : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly Dictionary<string, byte[]> _files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            private volatile bool _stopped;

            internal string Url { get; }
            internal bool Challenged { get; private set; }
            internal bool ReceivedAuthorization { get; private set; }
            internal bool Authenticated { get; private set; }

            internal GitHttpServer()
            {
                _listener.Start();
                Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/repo";
            }

            internal void Publish(string root)
            {
                _files["/repo/HEAD"] = File.ReadAllBytes(Path.Combine(root, "HEAD"));
                _files["/repo/info/refs"] = File.ReadAllBytes(Path.Combine(root, "info", "refs"));
                foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "objects"), "*", SearchOption.AllDirectories))
                {
                    _files["/repo/" + file.Substring(root.Length + 1).Replace('\\', '/')] = File.ReadAllBytes(file);
                }
            }

            internal async Task ServeAsync(Task? holdResponse = null)
            {
                while (!_stopped)
                {
                    try
                    {
                        using var client = await _listener.AcceptTcpClientAsync();
                        await RespondAsync(client.GetStream(), holdResponse);
                    }
                    catch (InvalidOperationException) when (_stopped) { }
                    catch (SocketException) when (_stopped) { }
                }
            }

            private async Task RespondAsync(NetworkStream stream, Task? holdResponse)
            {
                using var reader = new StreamReader(stream, Encoding.ASCII);
                var request = await reader.ReadLineAsync();
                if (request == null)
                {
                    return;
                }
                var path = request.Split(' ')[1].Split('?')[0];
                var authorized = false;
                while (await reader.ReadLineAsync() is { Length: > 0 } header)
                {
                    if (header.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
                    {
                        ReceivedAuthorization = true;
                        authorized = header == "Authorization: Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("alice:test-only"));
                    }
                }

                Authenticated |= authorized;
                if (authorized && holdResponse != null)
                {
                    await holdResponse;
                    return;
                }

                var status = "200 OK";
                var body = Array.Empty<byte>();
                if (!authorized)
                {
                    Challenged = true;
                    status = "401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"test\"";
                }
                else if (_files.TryGetValue(path, out var payload))
                {
                    body = payload;
                }
                else
                {
                    status = "404 Not Found";
                }
                var headers = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Length: {body.Length}\r\n\r\n");
#if NET10_0_OR_GREATER
                await stream.WriteAsync(headers);
                await stream.WriteAsync(body);
#else
                await stream.WriteAsync(headers, 0, headers.Length);
                await stream.WriteAsync(body, 0, body.Length);
#endif
            }

            internal void Stop()
            {
                _stopped = true;
                _listener.Stop();
            }

            public void Dispose() => Stop();
        }
    }
}
