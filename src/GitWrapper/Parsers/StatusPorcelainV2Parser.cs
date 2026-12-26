using System;
using System.Collections.Generic;
using System.Globalization;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses output of: git status --porcelain=v2 --branch -z
    /// </summary>
    public static class StatusPorcelainV2Parser
    {
        private static readonly char[] NullSeparator = { '\0' };
        private static readonly char[] SpaceSeparator = { ' ' };

        public static RepositoryStatus Parse(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return new RepositoryStatus(Array.Empty<StatusEntry>());
            }

            var tokens = output.Split(NullSeparator, StringSplitOptions.None);
            var entries = new List<StatusEntry>();

            string? branchName = null;
            ObjectId? headCommitId = null;
            string? upstreamBranchName = null;
            int? aheadBy = null;
            int? behindBy = null;

            for (var i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i];
                if (string.IsNullOrEmpty(token))
                {
                    continue;
                }

                var prefix = token[0];
                switch (prefix)
                {
                    case '#':
                        ParseHeader(token, ref branchName, ref headCommitId, ref upstreamBranchName, ref aheadBy, ref behindBy);
                        break;

                    case '1':
                        // 1 <XY> <sub> <mH> <mI> <mW> <hH> <hI> <path>
                        if (TryExtractAfterSpaces(token, 8, out var xy1, out var path1))
                        {
                            var state = MapXY(xy1);
                            entries.Add(new StatusEntry(path1, state));
                        }
                        break;

                    case '2':
                        // 2 <XY> <sub> <mH> <mI> <mW> <hH> <hI> <X><score> <path>\0<origPath>
                        if (TryExtractAfterSpaces(token, 9, out var xy2, out var path2))
                        {
                            string? origPath = null;
                            if (i + 1 < tokens.Length)
                            {
                                origPath = tokens[++i];
                            }

                            var state = MapXY(xy2);
                            entries.Add(new StatusEntry(path2, state, origPath));
                        }
                        break;

                    case 'u':
                        // u <XY> <sub> <m1> <m2> <m3> <mW> <h1> <h2> <h3> <path>
                        if (TryExtractAfterSpaces(token, 10, out _, out var pathU))
                        {
                            entries.Add(new StatusEntry(pathU, FileStatus.Conflicted));
                        }
                        break;

                    case '?':
                        if (token.Length > 2 && token[1] == ' ')
                        {
                            entries.Add(new StatusEntry(token.Substring(2), FileStatus.NewInWorkdir));
                        }
                        break;

                    case '!':
                        if (token.Length > 2 && token[1] == ' ')
                        {
                            entries.Add(new StatusEntry(token.Substring(2), FileStatus.Ignored));
                        }
                        break;
                }
            }

            return new RepositoryStatus(entries, branchName, headCommitId, upstreamBranchName, aheadBy, behindBy);
        }

        private static void ParseHeader(
            string line,
            ref string? branchName,
            ref ObjectId? headCommitId,
            ref string? upstreamBranchName,
            ref int? aheadBy,
            ref int? behindBy)
        {
            if (line.StartsWith("# branch.oid ", StringComparison.Ordinal))
            {
                var oid = line.Substring("# branch.oid ".Length).Trim();
                if (ObjectId.TryParse(oid, out var parsed))
                {
                    headCommitId = parsed;
                }
            }
            else if (line.StartsWith("# branch.head ", StringComparison.Ordinal))
            {
                var head = line.Substring("# branch.head ".Length).Trim();
                branchName = string.Equals(head, "(detached)", StringComparison.Ordinal) ? null : head;
            }
            else if (line.StartsWith("# branch.upstream ", StringComparison.Ordinal))
            {
                upstreamBranchName = line.Substring("# branch.upstream ".Length).Trim();
            }
            else if (line.StartsWith("# branch.ab ", StringComparison.Ordinal))
            {
                var ab = line.Substring("# branch.ab ".Length).Trim();
                var parts = ab.Split(SpaceSeparator, StringSplitOptions.RemoveEmptyEntries);
                foreach (var part in parts)
                {
                    if (part.StartsWith("+", StringComparison.Ordinal) &&
                        int.TryParse(part.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ahead))
                    {
                        aheadBy = ahead;
                    }
                    else if (part.StartsWith("-", StringComparison.Ordinal) &&
                             int.TryParse(part.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var behind))
                    {
                        behindBy = behind;
                    }
                }
            }
        }

        private static bool TryExtractAfterSpaces(string record, int spaceCount, out string xy, out string path)
        {
            xy = string.Empty;
            path = string.Empty;

            if (record.Length < 4 || record[1] != ' ')
            {
                return false;
            }

            xy = record.Substring(2, 2);

            var spacesFound = 0;
            for (var i = 0; i < record.Length; i++)
            {
                if (record[i] == ' ')
                {
                    spacesFound++;
                    if (spacesFound == spaceCount)
                    {
                        path = record.Substring(i + 1);
                        return true;
                    }
                }
            }

            return false;
        }

        private static FileStatus MapXY(string xy)
        {
            if (xy.Length < 2)
            {
                return FileStatus.Unaltered;
            }

            var status = FileStatus.Unaltered;

            switch (xy[0])
            {
                case 'M': status |= FileStatus.ModifiedInIndex; break;
                case 'A': status |= FileStatus.NewInIndex; break;
                case 'D': status |= FileStatus.DeletedFromIndex; break;
                case 'R': status |= FileStatus.RenamedInIndex; break;
                case 'C': status |= FileStatus.NewInIndex; break;
                case 'T': status |= FileStatus.TypeChangeInIndex; break;
            }

            switch (xy[1])
            {
                case 'M': status |= FileStatus.ModifiedInWorkdir; break;
                case 'A': status |= FileStatus.NewInWorkdir; break;
                case 'D': status |= FileStatus.DeletedFromWorkdir; break;
                case 'R': status |= FileStatus.RenamedInWorkdir; break;
                case 'T': status |= FileStatus.TypeChangeInWorkdir; break;
            }

            return status;
        }
    }
}
