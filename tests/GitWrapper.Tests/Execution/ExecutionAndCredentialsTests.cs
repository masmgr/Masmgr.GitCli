using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using GitWrapper.Credentials;
using GitWrapper.Exceptions;
using GitWrapper.Execution;
using GitWrapper.Models;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class ExecutionAndCredentialsTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OutputModes_ReturnTheSamePayloadAndTraceOncePerCommand(bool reportProgress)
        {
            var traces = new List<GitCommandTrace>();
            var executor = new CliWrapGitCommandExecutor(commandTracer: traces.Add);
            var request = new GitCommandRequest(new[] { "hash-object", "--stdin" },
                standardInput: "payload\n", progress: reportProgress ? new Progress<GitProgress>() : null);

            var text = await executor.ExecuteAsync(request);
            var binary = await executor.ExecuteBinaryAsync(request);
            using var destination = new MemoryStream();
            var streamed = await executor.ExecuteToStreamAsync(request, destination);

            Assert.True(ObjectId.TryParse(text.StandardOutput.Trim(), out _));
            Assert.Equal(Encoding.UTF8.GetBytes(text.StandardOutput), binary.StandardOutput);
            Assert.Equal(binary.StandardOutput, destination.ToArray());
            Assert.Empty(streamed.StandardOutput);
            Assert.Equal(3, traces.Count);
        }

#if NET48
        [Fact]
        [Trait("Category", "Concurrency")]
        public async Task ParallelShortCommands_CompleteAfterProcessAndPipesFinish()
        {
            // Exercise the executor directly so repository admission does not stagger completion.
            var executor = new CliWrapGitCommandExecutor();
            var request = new GitCommandRequest(new[] { "hash-object", "--stdin" }, standardInput: "parallel\n");
            using var stop = new CancellationTokenSource();
            var workers = new Task[6];
            for (var i = 0; i < workers.Length; i++)
            {
                workers[i] = RunCommandsAsync();
            }

            // A lost continuation can outlive the child process and its command timeout.
            var all = Task.WhenAll(workers);
            var completed = await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(45), stop.Token));
            stop.Cancel();
            Assert.Same(all, completed);
            await all;

            async Task RunCommandsAsync()
            {
                for (var i = 0; i < 8; i++)
                {
                    var result = await executor.ExecuteAsync(request, stop.Token);
                    Assert.True(ObjectId.TryParse(result.StandardOutput.Trim(), out _));
                }
            }
        }

        [Fact]
        public async Task CliWrap_ObservesExitBeforePipeSetupCompletes()
        {
            // Force the short-lived process to signal Exited before CliWrap starts its
            // asynchronous wait. A late subscription would wait forever for a second event.
            var run = Cli.Wrap("git").WithArguments("--version").ExecuteAsync(null, process =>
            {
                process.EnableRaisingEvents = true;
                Assert.True(process.WaitForExit(10000));
                Assert.True(process.HasExited);
            });

            using var watchdog = new CancellationTokenSource();
            var completed = await Task.WhenAny(run.Task, Task.Delay(TimeSpan.FromSeconds(5), watchdog.Token));
            watchdog.Cancel();
            Assert.Same(run.Task, completed);
            Assert.Equal(0, (await run.Task).ExitCode);
        }
#endif

        [Theory]
        [InlineData("fatal: not a git repository (or any of the parent directories): .git", typeof(RepositoryNotFoundException))]
        [InlineData("fatal: Unable to create '/repo/.git/index.lock': File exists.", typeof(LockedFileException))]
        [InlineData("remote: Invalid username or password.\nfatal: Authentication failed for 'https://example.com/repo.git/'", typeof(GitAuthenticationException))]
        [InlineData("! [rejected] main -> main (non-fast-forward)", typeof(NonFastForwardException))]
        [InlineData("nothing to commit, working tree clean", typeof(EmptyCommitException))]
        [InlineData("no changes added to commit (use \"git add\" and/or \"git commit -a\")", typeof(EmptyCommitException))]
        [InlineData("CONFLICT (content): Merge conflict in file.txt\nAutomatic merge failed; fix conflicts", typeof(MergeConflictException))]
        [InlineData("some unexpected git error", typeof(GitException))]
        [InlineData("fatal: not a git repository\nUnable to create index.lock", typeof(RepositoryNotFoundException))]
        [InlineData("Authentication failed\n[rejected] fetch first", typeof(GitAuthenticationException))]
        public void GitExceptionClassifier_ClassifiesKnownErrors(string stderr, Type expectedExceptionType)
        {
            var ex = GitExceptionClassifier.Classify(128, string.Empty, stderr, "git test");
            Assert.IsType(expectedExceptionType, ex);
        }

        [Fact]
        public async Task StreamLinesAsync_EnforcesTimeout()
        {
            var executor = new CliWrapGitCommandExecutor(defaultTimeout: TimeSpan.FromMilliseconds(1));
            var request = new GitCommandRequest(new[] { "hash-object", "--stdin" }, standardInput: new string('a', 1024 * 1024));
            await Assert.ThrowsAsync<TimeoutException>(async () =>
            {
                await foreach (var _ in executor.StreamLinesAsync(request)) { }
            });
        }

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

            var scope = creds.ApplyToEnvironment(env);
            Assert.Null(scope);
            Assert.True(env.ContainsKey("GIT_SSH_COMMAND"));
            Assert.Contains("C:/Users/test/.ssh/id_ed25519", env["GIT_SSH_COMMAND"]);
            Assert.Contains("StrictHostKeyChecking=no", env["GIT_SSH_COMMAND"]);
            Assert.Contains("IdentitiesOnly=yes", env["GIT_SSH_COMMAND"]);
        }

        [Fact]
        public void ObjectId_ValidatesSha1AndSha256()
        {
            var sha1 = new ObjectId("ABCDEF0123456789ABCDEF0123456789ABCDEF01");
            Assert.Equal("abcdef0123456789abcdef0123456789abcdef01", sha1.Sha);
            Assert.Equal("abcdef0", sha1.ShortSha);

            Assert.Throws<ArgumentException>(() => new ObjectId("not-a-valid-sha"));
            Assert.False(ObjectId.TryParse("12345", out _));
        }

        [Theory]
        [InlineData("git version 2.56.1.windows.1\r\n", "2.56.1")]
        [InlineData("git version 2.39.5 (Apple Git-154)", "2.39.5")]
        [InlineData("git version 2.23", "2.23")]
        [InlineData("git version invalid", null)]
        [InlineData("", null)]
        public void ParseVersion_RecognizesGitOutput(string output, string? expected) =>
            Assert.Equal(expected, Operations.GitVersionCommand.ParseVersion(output)?.ToString());

        [Fact]
        public void GitExecutableResolver_ThrowsGitNotFoundExceptionForMissingExplicitPath()
        {
            var missing = Path.Combine(Path.GetTempPath(), "non-existent-git-" + Guid.NewGuid().ToString("N") + ".exe");
            Assert.Throws<GitNotFoundException>(() => GitExecutableResolver.Resolve(missing));
        }

        [Fact]
        public async Task CliWrapGitCommandExecutor_RespectsCancellationToken()
        {
            var executor = new CliWrapGitCommandExecutor();
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                executor.ExecuteAsync(new GitCommandRequest(new[] { "--version" }), cts.Token));
        }

        [Fact]
        public async Task CliWrapGitCommandExecutor_ThrowsTimeoutExceptionWhenTimedOut()
        {
            var executor = new CliWrapGitCommandExecutor();
            // Request an impossibly short timeout on a command that must spawn a process.
            await Assert.ThrowsAsync<TimeoutException>(() =>
                executor.ExecuteAsync(
                    new GitCommandRequest(
                        new[] { "hash-object", "--stdin" },
                        standardInput: new string('a', 1024 * 64),
                        timeout: TimeSpan.FromMilliseconds(1))));
        }

        [Fact]
        public async Task GitAskPassScope_ScriptOutputsUsernameAndPasswordFromEnvironment()
        {
            var env = new Dictionary<string, string?>();
            using var scope = GitAskPassScope.Create("octocat", "ghp_TestToken_987", env);

            var userRes = await Cli.Wrap(scope.ScriptPath)
                .WithArguments(args => args.Add("Username for 'https://github.com':"))
                .WithEnvironmentVariables(env)
                .ExecuteBufferedAsync();

            var passRes = await Cli.Wrap(scope.ScriptPath)
                .WithArguments(args => args.Add("Password for 'https://octocat@github.com':"))
                .WithEnvironmentVariables(env)
                .ExecuteBufferedAsync();

            Assert.Equal("octocat", userRes.StandardOutput.Trim());
            Assert.Equal("ghp_TestToken_987", passRes.StandardOutput.Trim());
        }

        [Fact]
        public async Task GitAskPassScope_ScriptPreservesSpecialShellCharactersInPassword()
        {
            const string specialPassword = "p@ss!w&rd|<>%token";
            var env = new Dictionary<string, string?>();
            using var scope = GitAskPassScope.Create("user&name", specialPassword, env);

            var passRes = await Cli.Wrap(scope.ScriptPath)
                .WithArguments(args => args.Add("Password for 'https://example.com/a&b':"))
                .WithEnvironmentVariables(env)
                .ExecuteBufferedAsync();

            Assert.Equal(specialPassword, passRes.StandardOutput.TrimEnd('\r', '\n'));
        }

        [Fact]
        public void GitCommandSanitizer_MasksEmbeddedUrlCredentials()
        {
            var display = GitCommandSanitizer.FormatCommandForDisplay(new[]
            {
                "clone", "--", "https://alice:ghp_SuperSecret123@github.com/org/repo.git", "dest"
            });

            Assert.DoesNotContain("ghp_SuperSecret123", display);
            Assert.DoesNotContain("alice", display);
            Assert.Contains("https://***@github.com/org/repo.git", display);
        }

        [Fact]
        public void UsernamePasswordCredentials_AppliesAskPassScopeAndCleansUp()
        {
            var creds = new UsernamePasswordCredentials("alice", "s3cr3t");
            var env = new Dictionary<string, string?>();
            string? scriptPath;

            using (var scope = creds.ApplyToEnvironment(env))
            {
                Assert.NotNull(scope);
                scriptPath = env["GIT_ASKPASS"];
                Assert.NotNull(scriptPath);
                Assert.True(File.Exists(scriptPath));
            }

            Assert.False(File.Exists(scriptPath));
        }

        [Fact]
        public void GitExecutableResolver_ReturnsExplicitPathWhenFileExists()
        {
            var resolvedDefault = GitExecutableResolver.Resolve();
            var resolvedExplicit = GitExecutableResolver.Resolve(resolvedDefault);
            Assert.Equal(resolvedDefault, resolvedExplicit);
        }

        [Fact]
        public async Task CliWrapGitCommandExecutor_ExecuteBinaryAsync_ThrowsClassifiedExceptionOnFailure()
        {
            using var temp = new Integration.TempDirectory();
            var executor = new CliWrapGitCommandExecutor();

            await Assert.ThrowsAsync<RepositoryNotFoundException>(() =>
                executor.ExecuteBinaryAsync(new GitCommandRequest(new[] { "cat-file", "blob", "HEAD:missing" }, temp.Path)));
        }
    }
}
