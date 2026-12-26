using System;
using System.Collections.Generic;
using System.IO;
using GitWrapper.Credentials;
using GitWrapper.Exceptions;
using GitWrapper.Models;
using Xunit;

namespace GitWrapper.Tests.Execution
{
    public class ExecutionAndCredentialsTests
    {
        [Theory]
        [InlineData("fatal: not a git repository (or any of the parent directories): .git", typeof(RepositoryNotFoundException))]
        [InlineData("fatal: Unable to create '/repo/.git/index.lock': File exists.", typeof(LockedFileException))]
        [InlineData("remote: Invalid username or password.\nfatal: Authentication failed for 'https://example.com/repo.git/'", typeof(GitAuthenticationException))]
        [InlineData("! [rejected] main -> main (non-fast-forward)", typeof(NonFastForwardException))]
        [InlineData("nothing to commit, working tree clean", typeof(EmptyCommitException))]
        [InlineData("CONFLICT (content): Merge conflict in file.txt\nAutomatic merge failed; fix conflicts", typeof(MergeConflictException))]
        [InlineData("some unexpected git error", typeof(GitException))]
        public void GitExceptionClassifier_ClassifiesKnownErrors(string stderr, Type expectedExceptionType)
        {
            var ex = GitExceptionClassifier.Classify(128, string.Empty, stderr, "git test");
            Assert.IsType(expectedExceptionType, ex);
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
    }
}
