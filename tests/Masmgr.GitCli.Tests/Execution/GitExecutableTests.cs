using System;
using System.IO;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Execution;
using Xunit;

namespace Masmgr.GitCli.Tests.Execution
{
    public class GitExecutableTests
    {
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
        public void GitExecutableResolver_ReturnsExplicitPathWhenFileExists()
        {
            var resolvedDefault = GitExecutableResolver.Resolve();
            var resolvedExplicit = GitExecutableResolver.Resolve(resolvedDefault);
            Assert.Equal(resolvedDefault, resolvedExplicit);
        }
    }
}
