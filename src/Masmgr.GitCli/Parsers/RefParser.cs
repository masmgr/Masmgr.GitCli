using System;
using System.Collections.Generic;
using System.Globalization;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    /// <summary>
    /// Parses output of git for-each-ref for branches and tags.
    /// </summary>
    public static class RefParser
    {
        private const int RequiredBranchFieldCount = 4;
        private const int TagFieldCount = 9;
        private const string AheadPrefix = "ahead ";
        private const string BehindPrefix = "behind ";

        /// <summary>The <c>git for-each-ref --format</c> string expected by <see cref="ParseBranches"/>.</summary>
        public const string BranchFormat =
            "%(refname)%09%(refname:short)%09%(objectname)%09%(HEAD)%09%(upstream:short)%09%(upstream:track,nobracket)";

        // Repository queries add the symbolic target without changing the public six-field format.
        internal const string BranchWireFormat = BranchFormat + "%09%(symref)";

        /// <summary>The <c>git for-each-ref --format</c> string expected by <see cref="ParseTags"/>.</summary>
        public const string TagFormat =
            "%(refname)%1f%(refname:short)%1f%(objecttype)%1f%(objectname)%1f%(*objectname)%1f%(taggername)%1f%(taggeremail)%1f%(taggerdate:iso-strict)%1f%(contents)%1e";

        // Keep the public TagFormat compatible with existing consumers. Git adds
        // a newline after each formatted ref, including the trailing NUL.
        internal const string TagWireFormat =
            "%(refname)%00%(refname:short)%00%(objecttype)%00%(objectname)%00%(*objectname)%00%(taggername)%00%(taggeremail)%00%(taggerdate:iso-strict)%00%(contents)%00";

        internal static IReadOnlyList<Tag> ParseTagWire(string output)
        {
            var tags = new List<Tag>();
            var fields = new string[TagFieldCount];
            int offset = 0;
            while (offset < output.Length)
            {
                for (int i = 0; i < fields.Length; i++)
                {
                    if (!ParserPrimitives.TryReadField(output, ref offset, out fields[i]))
                    {
                        return tags;
                    }
                }
                fields[0] = fields[0].TrimStart(ParserPrimitives.LineSeparators);
                AddTag(tags, fields);
            }
            return tags;
        }

        /// <summary>Parses branch reference output formatted with <see cref="BranchFormat"/>.</summary>
        public static IReadOnlyList<Branch> ParseBranches(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<Branch>();
            }

            var lines = output.Split(ParserPrimitives.LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            var branches = new List<Branch>(lines.Length);

            foreach (var line in lines)
            {
                var fields = line.Split(ParserPrimitives.TabSeparator, StringSplitOptions.None);
                if (fields.Length < RequiredBranchFieldCount)
                {
                    continue;
                }

                var canonicalName = fields[0];
                var friendlyName = FriendlyName(canonicalName, fields[1]);
                var objectName = fields[2];
                var headMarker = fields[3];
                var upstream = fields.Length > 4 && !string.IsNullOrEmpty(fields[4]) ? fields[4] : null;
                var trackInfo = fields.Length > 5 ? fields[5] : string.Empty;

                var isRemote = canonicalName.StartsWith("refs/remotes/", StringComparison.Ordinal);
                if (isRemote && IsRemoteAlias(canonicalName, fields))
                {
                    continue;
                }

                var isHead = string.Equals(headMarker, "*", StringComparison.Ordinal);
                var tipId = ObjectId.TryParse(objectName, out var parsedTip) ? parsedTip : null;

                ParseAheadBehind(trackInfo, out var ahead, out var behind);

                branches.Add(new Branch(
                    friendlyName,
                    canonicalName,
                    tipId,
                    isRemote,
                    isHead,
                    upstream,
                    ahead,
                    behind));
            }

            return branches;
        }

        // Legacy BranchFormat has no symref field. Only that format needs the suffix heuristic.
        private static bool IsRemoteAlias(string canonicalName, string[] fields) =>
            fields.Length > 6 ? fields[6].Length != 0 : canonicalName.EndsWith("/HEAD", StringComparison.Ordinal);

        /// <summary>Parses tag reference output formatted with <see cref="TagFormat"/>.</summary>
        public static IReadOnlyList<Tag> ParseTags(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<Tag>();
            }

            var records = output.Split(ParserPrimitives.RecordSeparator, StringSplitOptions.RemoveEmptyEntries);
            var tags = new List<Tag>(records.Length);

            foreach (var rawRecord in records)
            {
                var record = rawRecord.TrimStart('\r', '\n');
                if (string.IsNullOrEmpty(record))
                {
                    continue;
                }

                var fields = record.Split(ParserPrimitives.FieldSeparator, TagFieldCount);
                if (fields.Length < TagFieldCount)
                {
                    continue;
                }

                AddTag(tags, fields);
            }

            return tags;
        }

        private static void AddTag(List<Tag> tags, string[] fields)
        {
            var tag = string.Equals(fields[2], "tag", StringComparison.Ordinal)
                ? ParseAnnotatedTag(fields)
                : ParseLightweightTag(fields);
            if (tag != null)
            {
                tags.Add(tag);
            }
        }

        private static Tag? ParseAnnotatedTag(string[] fields)
        {
            if (!ObjectId.TryParse(fields[3], out var tagObjectId) || tagObjectId == null)
            {
                return null;
            }

            var targetId = ObjectId.TryParse(fields[4], out var peeled) && peeled != null
                ? peeled
                : tagObjectId;

            var taggerName = fields[5];
            var taggerEmail = fields[6].Trim().Trim('<', '>');
            Signature? tagger = null;
            if (!string.IsNullOrEmpty(taggerName) || !string.IsNullOrEmpty(taggerEmail))
            {
                tagger = new Signature(taggerName, taggerEmail, ParserPrimitives.ParseIsoDateOrDefault(fields[7]));
            }

            return new Tag(
                FriendlyName(fields[0], fields[1]),
                fields[0],
                targetId,
                isAnnotated: true,
                tagObjectId: tagObjectId,
                annotationMessage: fields[8].TrimEnd('\r', '\n'),
                tagger: tagger);
        }

        private static Tag? ParseLightweightTag(string[] fields)
        {
            if (!ObjectId.TryParse(fields[3], out var targetId) || targetId == null)
            {
                return null;
            }

            return new Tag(FriendlyName(fields[0], fields[1]), fields[0], targetId, isAnnotated: false);
        }

        private static string FriendlyName(string canonicalName, string fallback)
        {
            var prefix = canonicalName.StartsWith("refs/remotes/", StringComparison.Ordinal) ? "refs/remotes/" :
                canonicalName.StartsWith("refs/heads/", StringComparison.Ordinal) ? "refs/heads/" :
                canonicalName.StartsWith("refs/tags/", StringComparison.Ordinal) ? "refs/tags/" : null;
            return prefix == null ? fallback : canonicalName.Substring(prefix.Length);
        }

        private static void ParseAheadBehind(string trackInfo, out int? ahead, out int? behind)
        {
            ahead = null;
            behind = null;

            if (string.IsNullOrWhiteSpace(trackInfo))
            {
                return;
            }

            var parts = trackInfo.Split(ParserPrimitives.CommaSeparator, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawPart in parts)
            {
                var part = rawPart.Trim();
                if (part.StartsWith(AheadPrefix, StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(part.Substring(AheadPrefix.Length).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var a))
                {
                    ahead = a;
                }
                else if (part.StartsWith(BehindPrefix, StringComparison.OrdinalIgnoreCase) &&
                         int.TryParse(part.Substring(BehindPrefix.Length).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
                {
                    behind = b;
                }
            }
        }
    }
}
