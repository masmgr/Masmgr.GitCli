using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CliWrap;
using CliWrap.Buffered;
using Masmgr.GitCli.Credentials;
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

            var scope = creds.ApplyToEnvironment(env);
            Assert.Null(scope);
            Assert.True(env.ContainsKey("GIT_SSH_COMMAND"));
            Assert.Contains("C:/Users/test/.ssh/id_ed25519", env["GIT_SSH_COMMAND"]);
            Assert.Contains("StrictHostKeyChecking=no", env["GIT_SSH_COMMAND"]);
            Assert.Contains("IdentitiesOnly=yes", env["GIT_SSH_COMMAND"]);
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

                    var userOut = await Cli.Wrap(scope.ScriptPath)
                        .WithArguments(args => args.Add("Username for 'https://example.com':"))
                        .WithEnvironmentVariables(env)
                        .ExecuteBufferedAsync();

                    var passOut = await Cli.Wrap(scope.ScriptPath)
                        .WithArguments(args => args.Add("Password for 'https://example.com':"))
                        .WithEnvironmentVariables(env)
                        .ExecuteBufferedAsync();

                    Assert.Equal(expectedUser, userOut.StandardOutput.TrimEnd('\r', '\n'));
                    Assert.Equal(expectedPass, passOut.StandardOutput.TrimEnd('\r', '\n'));
                }
            });

            await Task.WhenAll(tasks);

            // All generated paths must be distinct and cleaned up after disposal
            Assert.Equal(10, scriptPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(scriptPaths, p => Assert.False(File.Exists(p)));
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
    }
}
