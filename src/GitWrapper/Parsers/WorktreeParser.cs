using System;
using System.Collections.Generic;
using System.IO;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses output of <c>git worktree list --porcelain</c>.
    /// </summary>
    public static class WorktreeParser
    {
        /// <summary>Parses <c>git worktree list --porcelain</c> output into <see cref="WorktreeInfo"/> items.</summary>
        public static IReadOnlyList<WorktreeInfo> Parse(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<WorktreeInfo>();
            }

            using var lines = new StringReader(output);
            var results = new List<WorktreeInfo>();
            var current = default(WorktreeBuilder);

            while (lines.ReadLine() is string line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    Flush(ref current, results);
                    continue;
                }

                ApplyLine(line, ref current);
            }

            Flush(ref current, results);
            return results;
        }

        private static void ApplyLine(string line, ref WorktreeBuilder current)
        {
            if (line.StartsWith("worktree ", StringComparison.Ordinal))
            {
                current.Path = line.Substring("worktree ".Length);
            }
            else if (line.StartsWith("HEAD ", StringComparison.Ordinal))
            {
                var sha = line.Substring("HEAD ".Length).Trim();
                if (ObjectId.TryParse(sha, out var id))
                {
                    current.HeadId = ParserPrimitives.NonZero(id!);
                }
            }
            else if (line.StartsWith("branch ", StringComparison.Ordinal))
            {
                var fullRef = line.Substring("branch ".Length).Trim();
                current.BranchName = fullRef.StartsWith("refs/heads/", StringComparison.Ordinal)
                    ? fullRef.Substring("refs/heads/".Length)
                    : fullRef;
            }
            else if (string.Equals(line, "bare", StringComparison.Ordinal))
            {
                current.IsBare = true;
            }
            else if (string.Equals(line, "detached", StringComparison.Ordinal))
            {
                current.IsDetached = true;
            }
            else if (line.StartsWith("locked", StringComparison.Ordinal))
            {
                current.IsLocked = true;
            }
            else if (line.StartsWith("prunable", StringComparison.Ordinal))
            {
                current.IsPrunable = true;
            }
        }

        private static void Flush(ref WorktreeBuilder current, List<WorktreeInfo> results)
        {
            if (!string.IsNullOrEmpty(current.Path))
            {
                results.Add(new WorktreeInfo(
                    current.Path!,
                    current.HeadId,
                    current.BranchName,
                    current.IsBare,
                    current.IsDetached,
                    current.IsLocked,
                    current.IsPrunable));
            }

            current = default;
        }

        private struct WorktreeBuilder
        {
            public string? Path;
            public ObjectId? HeadId;
            public string? BranchName;
            public bool IsBare;
            public bool IsDetached;
            public bool IsLocked;
            public bool IsPrunable;
        }
    }
}
