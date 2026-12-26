using System;
using System.Collections.Generic;
using System.Globalization;
using GitWrapper.Models;

namespace GitWrapper.Parsers
{
    /// <summary>
    /// Parses output of git for-each-ref for branches and tags.
    /// </summary>
    public static class RefParser
    {
        public const string BranchFormat =
            "%(refname)%09%(refname:short)%09%(objectname)%09%(HEAD)%09%(upstream:short)%09%(upstream:track,nobracket)";

        public const string TagFormat =
            "%(refname)%1f%(refname:short)%1f%(objecttype)%1f%(objectname)%1f%(*objectname)%1f%(taggername)%1f%(taggeremail)%1f%(taggerdate:iso-strict)%1f%(contents)%1e";

        private static readonly char[] LineSeparators = { '\r', '\n' };
        private static readonly char[] TabSeparator = { '\t' };
        private static readonly char[] RecordSeparator = { '\x1e' };
        private static readonly char[] FieldSeparator = { '\x1f' };
        private static readonly char[] CommaSeparator = { ',' };

        public static IReadOnlyList<Branch> ParseBranches(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<Branch>();
            }

            var lines = output.Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries);
            var branches = new List<Branch>(lines.Length);

            foreach (var line in lines)
            {
                var fields = line.Split(TabSeparator, StringSplitOptions.None);
                if (fields.Length < 4)
                {
                    continue;
                }

                var canonicalName = fields[0];
                var friendlyName = fields[1];
                var objectName = fields[2];
                var headMarker = fields[3];
                var upstream = fields.Length > 4 && !string.IsNullOrEmpty(fields[4]) ? fields[4] : null;
                var trackInfo = fields.Length > 5 ? fields[5] : string.Empty;

                // Skip symbolic remote HEAD pointers like refs/remotes/origin/HEAD.
                if (canonicalName.StartsWith("refs/remotes/", StringComparison.Ordinal) &&
                    canonicalName.EndsWith("/HEAD", StringComparison.Ordinal))
                {
                    continue;
                }

                var isRemote = canonicalName.StartsWith("refs/remotes/", StringComparison.Ordinal);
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

        public static IReadOnlyList<Tag> ParseTags(string output)
        {
            if (string.IsNullOrEmpty(output))
            {
                return Array.Empty<Tag>();
            }

            var records = output.Split(RecordSeparator, StringSplitOptions.RemoveEmptyEntries);
            var tags = new List<Tag>(records.Length);

            foreach (var rawRecord in records)
            {
                var record = rawRecord.TrimStart('\r', '\n');
                if (string.IsNullOrEmpty(record))
                {
                    continue;
                }

                var fields = record.Split(FieldSeparator, StringSplitOptions.None);
                if (fields.Length < 9)
                {
                    continue;
                }

                var canonicalName = fields[0];
                var friendlyName = fields[1];
                var objectType = fields[2];
                var objectName = fields[3];
                var peeledObjectName = fields[4];
                var taggerName = fields[5];
                var taggerEmail = fields[6].Trim().Trim('<', '>');
                var taggerDateStr = fields[7];
                var contents = fields[8].TrimEnd('\r', '\n');

                var isAnnotated = string.Equals(objectType, "tag", StringComparison.Ordinal);

                if (isAnnotated)
                {
                    if (!ObjectId.TryParse(objectName, out var tagObjectId) || tagObjectId == null)
                    {
                        continue;
                    }

                    var targetId = ObjectId.TryParse(peeledObjectName, out var peeled) && peeled != null
                        ? peeled
                        : tagObjectId;

                    Signature? tagger = null;
                    if (!string.IsNullOrEmpty(taggerName) || !string.IsNullOrEmpty(taggerEmail))
                    {
                        DateTimeOffset.TryParse(taggerDateStr, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date);
                        tagger = new Signature(taggerName, taggerEmail, date);
                    }

                    tags.Add(new Tag(
                        friendlyName,
                        canonicalName,
                        targetId,
                        isAnnotated: true,
                        tagObjectId: tagObjectId,
                        annotationMessage: contents,
                        tagger: tagger));
                }
                else
                {
                    if (!ObjectId.TryParse(objectName, out var targetId) || targetId == null)
                    {
                        continue;
                    }

                    tags.Add(new Tag(
                        friendlyName,
                        canonicalName,
                        targetId,
                        isAnnotated: false));
                }
            }

            return tags;
        }

        private static void ParseAheadBehind(string trackInfo, out int? ahead, out int? behind)
        {
            ahead = null;
            behind = null;

            if (string.IsNullOrWhiteSpace(trackInfo))
            {
                return;
            }

            var parts = trackInfo.Split(CommaSeparator, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawPart in parts)
            {
                var part = rawPart.Trim();
                if (part.StartsWith("ahead ", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(part.Substring(6).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var a))
                {
                    ahead = a;
                }
                else if (part.StartsWith("behind ", StringComparison.OrdinalIgnoreCase) &&
                         int.TryParse(part.Substring(7).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
                {
                    behind = b;
                }
            }
        }
    }
}
