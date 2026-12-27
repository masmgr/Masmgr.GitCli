using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FsCheck;
using FsCheck.Xunit;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Tests.Execution;
using Masmgr.GitCli.Tests.Integration;
using Xunit;

namespace Masmgr.GitCli.Tests.Properties
{
    public class ModelAndExecutionPropertyTests
    {
        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void ObjectId_Sha1_NormalizesToLowercaseAndSatisfiesEquality(ValidSha1 sha)
        {
            var upper = new ObjectId(sha.Value.ToUpperInvariant());
            var lower = new ObjectId(sha.Value.ToLowerInvariant());

            Assert.Equal(lower, upper);
            Assert.True(upper == lower);
            Assert.False(upper != lower);
            Assert.Equal(lower.GetHashCode(), upper.GetHashCode());
            Assert.Equal(sha.Value.ToLowerInvariant(), upper.Sha);
            Assert.Equal(7, upper.ShortSha.Length);
            Assert.True(ObjectId.TryParse(sha.Value, out var parsed));
            Assert.Equal(lower, parsed);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void ObjectId_Sha256_NormalizesToLowercaseAndSatisfiesEquality(ValidSha256 sha)
        {
            var id1 = new ObjectId(sha.Value.ToUpperInvariant());
            var id2 = new ObjectId(sha.Value.ToLowerInvariant());

            Assert.Equal(id1, id2);
            Assert.Equal(id1.GetHashCode(), id2.GetHashCode());
            Assert.Equal(64, id1.Sha.Length);
            Assert.Equal(7, id1.ShortSha.Length);
        }

        [Property]
        public void ObjectId_InvalidStrings_AreRejectedConsistently(NonNull<string> raw)
        {
            var trimmed = raw.Get.Trim();
            var isValidHexLen = (trimmed.Length == 40 || trimmed.Length == 64) &&
                                IsAllHex(trimmed);

            if (isValidHexLen)
            {
                Assert.True(ObjectId.TryParse(raw.Get, out var id));
                Assert.NotNull(id);
            }
            else
            {
                Assert.False(ObjectId.TryParse(raw.Get, out var id));
                Assert.Null(id);
                Assert.Throws<ArgumentException>(() => new ObjectId(raw.Get));
            }
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void Signature_EqualityAndHashCode_AreConsistent(SingleLineText name, SingleLineText email)
        {
            var when = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.FromHours(9));
            var s1 = new Signature(name.Value, email.Value, when);
            var s2 = new Signature(name.Value, email.Value, when);

            Assert.Equal(s1, s2);
            Assert.Equal(s1.GetHashCode(), s2.GetHashCode());
        }

        [Property]
        public void GitExceptionClassifier_NeverThrowsOnArbitraryErrorOutputs(
            int exitCode,
            NonNull<string> stdout,
            NonNull<string> stderr)
        {
            var ex = GitExceptionClassifier.Classify(exitCode, stdout.Get, stderr.Get, "git test");

            Assert.NotNull(ex);
            Assert.Equal(exitCode, ex.ExitCode);
            Assert.Equal(stdout.Get, ex.StandardOutput);
            Assert.Equal(stderr.Get, ex.StandardError);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public async Task FileBatch_NormalizesAliasesButKeepsIndependentResults(GitRelativePath path)
        {
            using var temp = new TempDirectory();
            var record = new string('a', 40) + " blob 1\nx\n";
            var recorder = new RecordingGitCommandExecutor(stdout: record + record);
            var repo = recorder.CreateRepository(temp.Path);
            var alias = "\\" + path.Value.Replace('/', '\\');

            var files = await repo.Objects.ReadFilesBatchAsync("HEAD", new[] { path.Value, alias, path.Value });

            var spec = $"HEAD:{path.Value}\n";
            Assert.Equal(spec + spec, Assert.Single(recorder.Requests).StandardInput);
            Assert.Equal(2, files.Count);
            Assert.Equal(new byte[] { (byte)'x' }, files[path.Value]);
            Assert.Equal(files[path.Value], files[alias]);
            Assert.NotSame(files[path.Value], files[alias]);
        }

        [Property(Arbitrary = new[] { typeof(GitArbitraries) })]
        public void SshKeyCredentials_NormalizesBackslashesAndWrapsKeyPath(
            GitRelativePath keyPath,
            bool strictHostKeyChecking)
        {
            var windowsStylePath = @"C:\" + keyPath.Value.Replace('/', '\\');
            var creds = new SshKeyCredentials(windowsStylePath, strictHostKeyChecking);
            var env = new Dictionary<string, string?>();

            creds.ApplyToEnvironment(env);

            var sshCmd = env["GIT_SSH_COMMAND"];
            Assert.NotNull(sshCmd);
            Assert.Contains("ssh -i 'C:/" + keyPath.Value.Replace("'", "'\\''") + "'", sshCmd);
            Assert.Contains("IdentitiesOnly=yes", sshCmd);
            if (!strictHostKeyChecking)
            {
                Assert.Contains("StrictHostKeyChecking=no", sshCmd);
            }
            else
            {
                Assert.DoesNotContain("StrictHostKeyChecking=no", sshCmd);
            }
        }

        private static bool IsAllHex(string s)
        {
            for (var i = 0; i < s.Length; i++)
            {
                var c = s[i];
                var ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
