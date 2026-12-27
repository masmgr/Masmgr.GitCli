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
        // Field counts preceding the <path> field in Git porcelain v2 records:
        // Ordinary: 1 <XY> <sub> <mH> <mI> <mW> <hH> <hI> <path>
        // Renamed:  2 <XY> <sub> <mH> <mI> <mW> <hH> <hI> <X><score> <path>\0<origPath>
        // Unmerged: u <XY> <sub> <m1> <m2> <m3> <mW> <h1> <h2> <h3> <path>
        private const int OrdinaryHeaderSpaces = 8;
        private const int RenamedHeaderSpaces = 9;
        private const int UnmergedHeaderSpaces = 10;

        /// <summary>Parses <c>git status --porcelain=v2 --branch -z</c> output into a <see cref="RepositoryStatus"/>.</summary>
        public static RepositoryStatus Parse(string output) => ParseRecords(output, true).ToStatus();

        internal static ParsedStatus ParseRecords(string output, bool includeUntracked)
        {
            var status = new ParsedStatus();
            if (string.IsNullOrEmpty(output))
            {
                return status;
            }

            var tokens = output.Split(ParserPrimitives.NullSeparator, StringSplitOptions.None);
            var entries = status.Entries;

            for (var i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i];
                if (string.IsNullOrEmpty(token))
                {
                    continue;
                }

                switch (token[0])
                {
                    case '#':
                        ParseHeader(token, status);
                        break;

                    case '1':
                        if (TryExtractAfterSpaces(token, OrdinaryHeaderSpaces, out var xy1, out var path1))
                        {
                            entries.Add(new StatusEntry(path1, MapXY(xy1)));
                        }
                        break;

                    case '2':
                        if (TryExtractAfterSpaces(token, RenamedHeaderSpaces, out var xy2, out var path2))
                        {
                            var origPath = i + 1 < tokens.Length ? tokens[++i] : null;
                            entries.Add(new StatusEntry(path2, MapXY(xy2), origPath));
                        }
                        break;

                    case 'u':
                        if (TryExtractAfterSpaces(token, UnmergedHeaderSpaces, out _, out var pathU))
                        {
                            entries.Add(new StatusEntry(pathU, FileStatus.Conflicted));
                        }
                        break;

                    case '?' when includeUntracked:
                        AddPathEntry(entries, token, FileStatus.NewInWorkdir);
                        break;

                    case '!':
                        AddPathEntry(entries, token, FileStatus.Ignored);
                        break;
                }
            }

            return status;
        }

        private static void AddPathEntry(List<StatusEntry> entries, string token, FileStatus status)
        {
            if (token.Length > 2 && token[1] == ' ')
            {
                entries.Add(new StatusEntry(token.Substring(2), status));
            }
        }

        private static void ParseHeader(string line, ParsedStatus header)
        {
            if (line.StartsWith("# branch.oid ", StringComparison.Ordinal))
            {
                var oid = line.Substring("# branch.oid ".Length).Trim();
                if (ObjectId.TryParse(oid, out var parsed))
                {
                    header.HeadCommitId = ParserPrimitives.NonZero(parsed!);
                }
            }
            else if (line.StartsWith("# branch.head ", StringComparison.Ordinal))
            {
                header.BranchName = line.Substring("# branch.head ".Length).Trim();
            }
            else if (line.StartsWith("# branch.upstream ", StringComparison.Ordinal))
            {
                header.UpstreamBranchName = line.Substring("# branch.upstream ".Length).Trim();
            }
            else if (line.StartsWith("# branch.ab ", StringComparison.Ordinal))
            {
                var ab = line.Substring("# branch.ab ".Length).Trim();
                var parts = ab.Split(ParserPrimitives.SpaceSeparator, StringSplitOptions.RemoveEmptyEntries);
                foreach (var part in parts)
                {
                    if (part.StartsWith("+", StringComparison.Ordinal) &&
                        int.TryParse(part.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ahead))
                    {
                        header.AheadBy = ahead;
                    }
                    else if (part.StartsWith("-", StringComparison.Ordinal) &&
                             int.TryParse(part.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var behind))
                    {
                        header.BehindBy = behind;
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

            return MapIndexStatus(xy[0]) | MapWorkdirStatus(xy[1]);
        }

        private static FileStatus MapIndexStatus(char code) => code switch
        {
            'M' => FileStatus.ModifiedInIndex,
            'A' => FileStatus.NewInIndex,
            'D' => FileStatus.DeletedFromIndex,
            'R' => FileStatus.RenamedInIndex,
            'C' => FileStatus.NewInIndex,
            'T' => FileStatus.TypeChangeInIndex,
            _ => FileStatus.Unaltered
        };

        private static FileStatus MapWorkdirStatus(char code) => code switch
        {
            'M' => FileStatus.ModifiedInWorkdir,
            'A' => FileStatus.NewInWorkdir,
            'D' => FileStatus.DeletedFromWorkdir,
            'R' => FileStatus.RenamedInWorkdir,
            'T' => FileStatus.TypeChangeInWorkdir,
            _ => FileStatus.Unaltered
        };

        // Porcelain uses the same text for a detached HEAD and a branch named "(detached)".
        // Keep that text until the caller has a chance to supply the actual HEAD state.
        internal sealed class ParsedStatus
        {
            internal List<StatusEntry> Entries { get; } = new List<StatusEntry>();
            internal string? BranchName;
            internal ObjectId? HeadCommitId;
            internal string? UpstreamBranchName;
            internal int? AheadBy;
            internal int? BehindBy;

            internal bool HasDetachedMarker => BranchName == "(detached)";

            internal RepositoryStatus ToStatus(bool? isHeadDetached = null) =>
                new RepositoryStatus(Entries, (isHeadDetached ?? HasDetachedMarker) ? null : BranchName,
                    HeadCommitId, UpstreamBranchName, AheadBy, BehindBy);
        }
    }
}
