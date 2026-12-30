using System;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class GitExceptionTests
    {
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

        [Theory]
        [InlineData("http.extraHeader", "\r\n")]
        [InlineData("HTTP.https://example.invalid/.extraHeader", "\n")]
        public void ExtraHeader_MasksCompleteArgumentsAndNullDelimitedValues(string key, string newline)
        {
            var value = "X-Meta: value" + newline + "Authorization: Bearer secret";
            var args = new[] { "-c", key + "=" + value, "status" };
            Assert.Equal($"git -c {key}=*** status", GitCommandSanitizer.FormatCommandForDisplay(args));
            Assert.Equal($"git config {key} ***", GitCommandSanitizer.FormatCommandForDisplay(new[] { "config", key, value }));

            var output = $"user.name\nAlice\0{key}{newline}{value}\0core.bare\nfalse\0";
            var error = GitExceptionClassifier.ClassifyCommand(1, output, key + "=" + value, args);
            Assert.Equal($"user.name\nAlice\0{key}{newline}***\0core.bare\nfalse\0", error.StandardOutput);
            Assert.Equal(key + "=***", error.StandardError);
            Assert.DoesNotContain("secret", error.Message);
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
    }
}
