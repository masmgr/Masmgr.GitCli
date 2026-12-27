using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Tests.Integration;
using Xunit;

namespace Masmgr.GitCli.Tests.Properties
{
    public enum RepoOpKind
    {
        WriteFile,
        DeleteFile,
        StageAll,
        UnstageFile,
        Commit,
        ResetHardHead
    }

    public sealed class RepoOperationStep
    {
        public RepoOpKind Kind { get; }

        public string FileName { get; }

        public string Content { get; }

        public RepoOperationStep(RepoOpKind kind, string fileName, string content)
        {
            Kind = kind;
            FileName = fileName;
            Content = content;
        }

        public override string ToString() => $"{Kind}({FileName})";
    }

    public sealed class RepoOperationSequence
    {
        public IReadOnlyList<RepoOperationStep> Steps { get; }

        public RepoOperationSequence(IReadOnlyList<RepoOperationStep> steps)
        {
            Steps = steps;
        }

        public override string ToString() => string.Join(" -> ", Steps.Select(s => s.ToString()));
    }

    public static class StatefulRepoArbitraries
    {
        private static readonly string[] FilePool = { "alpha.txt", "beta.txt", "docs/日本語.txt" };
        private static readonly string[] ContentPool = { "v1\n", "v2\nline2\n", "日本語データ\n" };
        private static readonly RepoOpKind[] OpPool =
        {
            RepoOpKind.WriteFile,
            RepoOpKind.WriteFile,
            RepoOpKind.StageAll,
            RepoOpKind.Commit,
            RepoOpKind.DeleteFile,
            RepoOpKind.UnstageFile,
            RepoOpKind.ResetHardHead
        };

        public static Arbitrary<RepoOperationSequence> Sequences()
        {
            var stepGen =
                from kind in Gen.Elements(OpPool)
                from file in Gen.Elements(FilePool)
                from content in Gen.Elements(ContentPool)
                select new RepoOperationStep(kind, file, content);

            return Gen.Choose(5, 9)
                .SelectMany(len => stepGen.ArrayOf(len))
                .Select(arr => new RepoOperationSequence(arr))
                .ToArbitrary();
        }
    }

    [Trait("Category", "StatefulPBT")]
    public class StatefulRepositoryPropertyTests
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        [Property(MaxTest = 5, Arbitrary = new[] { typeof(StatefulRepoArbitraries) })]
        public void RandomRepositoryOperations_MaintainModelInvariants(RepoOperationSequence sequence)
        {
            using var temp = new TempDirectory();
            var repo = GitRepository.Init(temp.Path, new InitOptions { InitialBranchName = "main" });
            repo.Config.Set("user.name", "Model User");
            repo.Config.Set("user.email", "model@example.com");
            repo.Config.Set("commit.gpgsign", "false");
            repo.Config.Set("core.autocrlf", "false");

            var working = new Dictionary<string, string>(StringComparer.Ordinal);
            var staged = new Dictionary<string, string>(StringComparer.Ordinal);
            var head = new Dictionary<string, string>(StringComparer.Ordinal);
            var commitCount = 0;

            foreach (var step in sequence.Steps)
            {
                ApplyStep(repo, temp.Path, step, working, staged, head, ref commitCount);
                AssertInvariants(repo, working, staged, head, commitCount);
            }
        }

        private static void ApplyStep(
            GitRepository repo,
            string rootPath,
            RepoOperationStep step,
            Dictionary<string, string> working,
            Dictionary<string, string> staged,
            Dictionary<string, string> head,
            ref int commitCount)
        {
            var fullPath = Path.Combine(rootPath, step.FileName);

            switch (step.Kind)
            {
                case RepoOpKind.WriteFile:
                    Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                    File.WriteAllText(fullPath, step.Content, Utf8NoBom);
                    working[step.FileName] = step.Content;
                    break;

                case RepoOpKind.DeleteFile:
                    if (working.Remove(step.FileName) && File.Exists(fullPath))
                    {
                        File.Delete(fullPath);
                    }
                    break;

                case RepoOpKind.StageAll:
                    repo.StageAll();
                    CopyDict(working, staged);
                    break;

                case RepoOpKind.UnstageFile:
                    if (staged.ContainsKey(step.FileName) || head.ContainsKey(step.FileName))
                    {
                        repo.Unstage(step.FileName);
                        if (head.TryGetValue(step.FileName, out var headVal))
                        {
                            staged[step.FileName] = headVal;
                        }
                        else
                        {
                            staged.Remove(step.FileName);
                        }
                    }
                    break;

                case RepoOpKind.Commit:
                    if (AreEqual(staged, head))
                    {
                        Assert.Throws<EmptyCommitException>(() =>
                            repo.Commit("Empty", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature));
                    }
                    else
                    {
                        repo.Commit($"Commit #{commitCount + 1}", TempDirectory.DefaultSignature, TempDirectory.DefaultSignature);
                        CopyDict(staged, head);
                        commitCount++;
                    }
                    break;

                case RepoOpKind.ResetHardHead:
                    if (commitCount > 0)
                    {
                        repo.Reset(ResetMode.Hard, "HEAD");
                        // Reset --hard restores tracked files and index to HEAD; untracked files remain on disk.
                        var untrackedKeys = working.Keys.Where(k => !staged.ContainsKey(k) && !head.ContainsKey(k)).ToList();
                        var preservedUntracked = untrackedKeys.ToDictionary(k => k, k => working[k], StringComparer.Ordinal);
                        CopyDict(head, staged);
                        CopyDict(head, working);
                        foreach (var kvp in preservedUntracked)
                        {
                            working[kvp.Key] = kvp.Value;
                        }
                    }
                    break;
            }
        }

        private static void AssertInvariants(
            GitRepository repo,
            Dictionary<string, string> working,
            Dictionary<string, string> staged,
            Dictionary<string, string> head,
            int commitCount)
        {
            var commits = repo.Commits.QueryBy();
            Assert.Equal(commitCount, commits.Count);

            var status = repo.RetrieveStatus();
            var expectedDirty = !AreEqual(working, head) || !AreEqual(staged, head);
            Assert.Equal(expectedDirty, status.IsDirty);

            if (commitCount > 0 && head.Count > 0)
            {
                var headBlobs = repo.Objects.ReadFilesBatch("HEAD", head.Keys);
                Assert.Equal(head.Count, headBlobs.Count);
                foreach (var kvp in head)
                {
                    Assert.NotNull(headBlobs[kvp.Key]);
                    Assert.Equal(kvp.Value, Utf8NoBom.GetString(headBlobs[kvp.Key]!));
                }
            }
        }

        private static void CopyDict(Dictionary<string, string> source, Dictionary<string, string> destination)
        {
            destination.Clear();
            foreach (var kvp in source)
            {
                destination[kvp.Key] = kvp.Value;
            }
        }

        private static bool AreEqual(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }

            foreach (var kvp in a)
            {
                if (!b.TryGetValue(kvp.Key, out var otherVal) || !string.Equals(kvp.Value, otherVal, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
