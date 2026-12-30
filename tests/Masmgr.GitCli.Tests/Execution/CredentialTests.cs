using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class CredentialTests
    {
        [Fact]
        public void GitAskPassScope_CreatesAndCleansUpTempScriptWithoutWritingSecrets()
        {
            var env = new Dictionary<string, string?>();
            string scriptPath;

            using (var scope = GitAskPassScope.Create("my-user", "super-secret-token-123", env))
            {
                scriptPath = scope.ScriptPath;
                Assert.True(File.Exists(scriptPath));
                Assert.Equal(scriptPath, env["GIT_ASKPASS"]);
                Assert.Equal("0", env["GIT_TERMINAL_PROMPT"]);

                var scriptContent = File.ReadAllText(scriptPath);
                Assert.DoesNotContain("super-secret-token-123", scriptContent);
                Assert.DoesNotContain("my-user", scriptContent);
            }

            Assert.False(File.Exists(scriptPath));
        }

        [Fact]
        public void SshKeyCredentials_ConfiguresGitSshCommand()
        {
            var env = new Dictionary<string, string?>();
            var creds = new SshKeyCredentials(@"C:\Users\test\.ssh\id_ed25519", strictHostKeyChecking: false);

            creds.ApplyToEnvironment(env);
            Assert.True(env.ContainsKey("GIT_SSH_COMMAND"));
            Assert.Contains("C:/Users/test/.ssh/id_ed25519", env["GIT_SSH_COMMAND"]);
            Assert.Contains("StrictHostKeyChecking=no", env["GIT_SSH_COMMAND"]);
            Assert.Contains("IdentitiesOnly=yes", env["GIT_SSH_COMMAND"]);
        }

        private static async Task<string> FillAsync(Dictionary<string, string?> environment)
        {
            environment["LC_ALL"] = "C";
            var result = await Cli.Wrap(GitExecutableResolver.Resolve())
                .WithArguments(new[] { "-c", "credential.helper=", "-c", "credential.useHttpPath=true", "credential", "fill" })
                .WithStandardInputPipe(PipeSource.FromString("protocol=https\nhost=username.example\npath=a\"&b!|c\n\n"))
                .WithEnvironmentVariables(environment)
                .ExecuteBufferedAsync(System.Text.Encoding.UTF8);
            return result.StandardOutput;
        }

        [Fact]
        public async Task GitAskPassScope_RoundTripsUtf8AndShellCharactersThroughGit()
        {
            const string password = "秘密p@ss!w&rd|<>%token\"$";
            var env = new Dictionary<string, string?>();
            using var scope = GitAskPassScope.Create("利用者&name", password, env);
            var output = await FillAsync(env);
            Assert.Contains("username=利用者&name", output);
            Assert.Contains("password=" + password, output);
#if NET10_0_OR_GREATER
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(scope.ScriptPath));
            }
#endif
        }

        [Fact]
        [Trait("Category", "Concurrency")]
        public async Task GitAskPassScope_ConcurrentCreationExecutionAndDisposal_HasNoCollisions()
        {
            var scriptPaths = new string[10];

            var tasks = Enumerable.Range(0, 10).Select(async i =>
            {
                var expectedUser = $"user_{i}";
                var expectedPass = $"pass!_{i}&secret";
                var env = new Dictionary<string, string?>();

                using (var scope = GitAskPassScope.Create(expectedUser, expectedPass, env))
                {
                    scriptPaths[i] = scope.ScriptPath;

                    var output = await FillAsync(env);
                    Assert.Contains("username=" + expectedUser, output);
                    Assert.Contains("password=" + expectedPass, output);
                }
            });

            await Task.WhenAll(tasks);

            // All generated paths must be distinct and cleaned up after disposal
            Assert.Equal(10, scriptPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(scriptPaths, p => Assert.False(File.Exists(p)));
        }

        [Fact]
        public async Task CredentialHelper_RestrictsCredentialsAndDisablesStorage()
        {
            using var temp = new Integration.TempDirectory();
            var repo = await GitRepository.InitAsync(temp.Path);
            await repo.Config.SetAsync("credential.helper", "store --file=stored");
            const string password = "p@ss!w&rd|<>%token";
            var request = new GitCommandRequest(new[] { "clone", "--recurse-submodules", "--", "https://username.example/repo", "dest" },
                temp.Path, credentials: new UsernamePasswordCredentials("alice", password));
            using var invocation = await GitCommandInvocation.CreateAsync(new CliWrapGitCommandExecutor(), request, default);
            var command = invocation.Command;
            Assert.DoesNotContain(password, command.Arguments);

            // Exercise the same config and environment as a child Git process, without a network server.
            var prefix = command.Arguments.Substring(0, command.Arguments.IndexOf("clone ", StringComparison.Ordinal));
            Task<BufferedCommandResult> Credential(string action, string input) =>
                command.WithArguments(prefix + "credential " + action)
                    .WithStandardInputPipe(PipeSource.FromString(input)).ExecuteBufferedAsync().Task;

            var allowed = await Credential("fill", "protocol=https\nhost=username.example\n\n");
            Assert.Equal(0, allowed.ExitCode);
            Assert.Contains("password=" + password, allowed.StandardOutput);
            Assert.Equal(0, (await Credential("approve", allowed.StandardOutput)).ExitCode);
            Assert.False(File.Exists(Path.Combine(temp.Path, "stored")));
            foreach (var url in new[] { "https://username.example.other", "https://username.example:8443",
                "http://username.example", "https://other/username.example" })
            {
                var denied = await Credential("fill", "url=" + url + "\n\n");
                Assert.NotEqual(0, denied.ExitCode);
                Assert.DoesNotContain(password, denied.StandardOutput);
            }
        }

        [Theory]
        [InlineData("https://EXAMPLE.invalid:443/repo", "https://example.invalid")]
        [InlineData("https://example.invalid/repo", "https://EXAMPLE.invalid:443")]
        [InlineData("http://example.invalid/repo", "http://EXAMPLE.invalid:80")]
        [InlineData("https://EXAMPLE.invalid:8443/repo", "https://example.invalid:8443")]
        public async Task EquivalentOrigins_ReceiveCredentials(string source, string challenge)
        {
            var request = new GitCommandRequest(new[] { "clone", source, "dest" },
                credentials: new UsernamePasswordCredentials("alice", "test-only"));
            using var invocation = await GitCommandInvocation.CreateAsync(new CliWrapGitCommandExecutor(), request, default);
            var command = invocation.Command;
            var prefix = command.Arguments.Substring(0, command.Arguments.IndexOf("clone ", StringComparison.Ordinal));
            var result = await command.WithArguments(prefix + "credential fill")
                .WithStandardInputPipe(PipeSource.FromString("url=" + challenge + "\n\n")).ExecuteBufferedAsync();
            Assert.Equal(0, result.ExitCode);
            Assert.Contains("password=test-only", result.StandardOutput);
        }

        [Fact]
        public async Task Lookup_StopsBeforeTransferWhenDeadlineAlreadyExpired()
        {
            using var temp = new Integration.TempDirectory();
            var repo = await GitRepository.InitAsync(temp.Path);
            await repo.Config.SetAsync("remote.origin.url", "https://example.invalid/repo");
            var executor = new CliWrapGitCommandExecutor(commandTracer: _ =>
                System.Threading.Thread.Sleep(TimeSpan.FromMilliseconds(1200)));
            var request = new GitCommandRequest(new[] { "fetch", "origin" }, temp.Path,
                credentials: new UsernamePasswordCredentials("alice", "test-only"), timeout: TimeSpan.FromSeconds(1));
            await Assert.ThrowsAsync<TimeoutException>(async () =>
            {
                using var invocation = await GitCommandInvocation.CreateAsync(executor, request, default);
            });
        }

        [Theory]
        [InlineData("clone", "--no-checkout")]
        [InlineData("clone", "--filter=blob:none")]
        [InlineData("fetch", "--no-tags")]
        [InlineData("ls-remote", "--symref")]
        [InlineData("push", "--atomic")]
        public async Task StandaloneOptions_KeepTheSpecifiedRemote(string command, string option)
        {
            const string url = "https://target.example/repo";
            var executor = new CliWrapGitCommandExecutor();
            var credentials = new UsernamePasswordCredentials("alice", "test-only");
            foreach (var args in new[] { new[] { command, option, "--", url }, new[] { command, option, url } })
            {
                var request = new GitCommandRequest(args, credentials: credentials);
                Assert.Equal("https://target.example", await HttpCredentialScope.ResolveAsync(executor, request, default));
            }
        }

        [Fact]
        public async Task ExplicitCredentialTarget_PreservesTheRequestAndOverridesInference()
        {
            using var temp = new Integration.TempDirectory();
            var repo = await GitRepository.InitAsync(temp.Path);
            await repo.Config.SetAsync("remote.team.url", "https://read.example/repo");
            await repo.Config.SetAsync("remote.team.pushurl", "https://write.example/repo");
            var executor = new CliWrapGitCommandExecutor();
            var request = new GitCommandRequest(new[] { "push", "--porcelain", "--", "team", "main" },
                temp.Path, "input", new Dictionary<string, string?> { ["TEST_VALUE"] = "value" },
                new UsernamePasswordCredentials("alice", "test-only"), false, TimeSpan.FromSeconds(10), new Progress<GitProgress>());
            var scoped = request.WithCredentialTarget("team");
            Assert.Null(request.CredentialTarget);
            Assert.Null(await HttpCredentialScope.ResolveAsync(executor, request, default));
            Assert.Equal("team", scoped.CredentialTarget);
            Assert.Equal("https://write.example", await HttpCredentialScope.ResolveAsync(executor, scoped, default));
            Assert.Equal(request.Arguments, scoped.Arguments);
            Assert.Equal(request.WorkingDirectory, scoped.WorkingDirectory);
            Assert.Equal(request.StandardInput, scoped.StandardInput);
            Assert.Equal("value", scoped.EnvironmentVariables!["TEST_VALUE"]);
            Assert.Same(request.Credentials, scoped.Credentials);
            Assert.False(scoped.ThrowOnNonZeroExitCode);
            Assert.Equal(request.Timeout, scoped.Timeout);
            Assert.Same(request.Progress, scoped.Progress);

            var pinned = scoped.WithCredentialTarget("https://EXAMPLE.invalid:443/repo");
            Assert.Equal("https://example.invalid", await HttpCredentialScope.ResolveAsync(executor, pinned, default));
            Assert.Throws<ArgumentException>(() => request.WithCredentialTarget(" "));
            Assert.Throws<ArgumentException>(() => request.WithCredentialTarget("team\0other"));
        }

        [Fact]
        public async Task NamedRemote_UsesPushUrlOnlyForPush()
        {
            using var temp = new Integration.TempDirectory();
            var repo = await GitRepository.InitAsync(temp.Path);
            await repo.Config.SetAsync("remote.origin.url", "https://read.example/repo");
            await repo.Config.SetAsync("remote.origin.pushurl", "https://write.example:8443/repo");
            var executor = new CliWrapGitCommandExecutor();
            var credentials = new UsernamePasswordCredentials("alice", "test");
            Task<string?> Resolve(params string[] args) => HttpCredentialScope.ResolveAsync(executor,
                new GitCommandRequest(args, temp.Path, credentials: credentials), default);
            Assert.Equal("https://read.example", await Resolve("fetch", "--", "origin"));
            Assert.Equal("https://read.example", await Resolve("pull"));
            Assert.Equal("https://read.example", await Resolve("submodule", "update"));
            Assert.Equal("https://write.example:8443", await Resolve("push", "--", "origin"));
            Assert.Null(await Resolve("clone", "--", temp.Path, "destination"));
            Assert.Equal("https://write.example:8443", await Resolve("push", "origin", "main"));
            const string url = "https://target.example/repo";
            foreach (var command in new[] { "clone", "ls-remote", "fetch", "pull", "push" })
            {
                Assert.Equal("https://target.example", await Resolve(command, url));
                Assert.Equal("https://target.example", await Resolve(command, "--", url));
            }
            Assert.Equal("https://target.example", await Resolve("clone", "--depth", "1", url, "dest"));
            Assert.Null(await Resolve("fetch", "--unknown", url));
            Assert.Null(await Resolve("push", "--unknown=value", url));
            Assert.Null(await Resolve("push"));
            Assert.Null(await Resolve("status", "--", url));
        }

        [Fact]
        public void KnownHostsPath_PreservesInnerQuotes()
        {
            var env = new Dictionary<string, string?>();
            new SshKeyCredentials("key", knownHostsFilePath: "dir with spaces/known_hosts").ApplyToEnvironment(env);
            Assert.Contains("UserKnownHostsFile='\"dir with spaces/known_hosts\"'", env["GIT_SSH_COMMAND"]);
        }

        [Fact]
        public async Task CommandTrace_MasksMultilineHeaderWithoutHidingLaterArguments()
        {
            var traces = new List<GitCommandTrace>();
            var executor = new CliWrapGitCommandExecutor(commandTracer: traces.Add);
            const string key = "http.https://example.invalid/.extraHeader";
            const string value = "X-Meta: value\r\nAuthorization: Bearer test-only";
            var result = await executor.ExecuteAsync(new GitCommandRequest(
                new[] { "-c", key + "=" + value, "config", "--null", "--get", key }));
            Assert.Contains("test-only", result.StandardOutput);
            Assert.Equal($"git -c {key}=*** config --null --get {key}", Assert.Single(traces).Command);
        }

        [Fact]
        public void Sanitizer_MasksHeadersAndPasswordsWithAtSigns()
        {
            Assert.Equal("https://***@host/path", GitCommandSanitizer.SanitizeText("https://user:p@ss@host/path"));
            Assert.Equal("http.extraHeader=***", GitCommandSanitizer.SanitizeText("http.extraHeader=Authorization: Bearer secret"));
            Assert.DoesNotContain("secret", GitCommandSanitizer.FormatCommandForDisplay(
                new[] { "config", "http.https://example.com/.extraHeader", "Authorization: Basic secret" }));
        }
    }
}
