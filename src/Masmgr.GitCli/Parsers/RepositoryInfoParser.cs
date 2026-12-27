using System;
using System.IO;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Parsers
{
    internal static class RepositoryInfoParser
    {
        // The caller checks the exit code and diagnostic before accepting a missing HEAD line.
        internal static (string GitDirectory, bool IsBare, string? WorkTree, string? HeadReference)? Parse(string output, bool headOmitted)
        {
            using var lines = new StringReader(output);
            var header = RepositoryLocationParser.ReadHeader(lines);
            if (header == null)
            {
                return null;
            }

            var workTree = header.Value.IsBare ? null : lines.ReadLine();
            if (!header.Value.IsBare && !RepositoryLocationParser.IsPath(workTree))
            {
                return null;
            }

            var head = lines.ReadLine();
            if (lines.ReadLine() != null)
            {
                return null;
            }

            if (headOmitted ? head != null : !IsHeadReference(head))
            {
                return null;
            }

            return (header.Value.GitDirectory, header.Value.IsBare, workTree, head);
        }

        // show-ref --hash --dereference emits a bare ID and, for an annotated tag,
        // a second line with the peeled ID followed by the literal " HEAD^{}".
        internal static ObjectId ParseDereferencedHead(string output)
        {
            const string suffix = " HEAD^{}";
            using var lines = new StringReader(output);
            var first = lines.ReadLine();
            if (first == null || !ObjectId.IsValidLength(first.Length))
            {
                throw new InvalidDataException("Git returned an invalid HEAD ID.");
            }
            var tip = ParserPrimitives.ParseObjectId(first);
            var peeled = lines.ReadLine();
            if (peeled == null)
            {
                return tip;
            }
            if (peeled.Length != first.Length + suffix.Length ||
                !peeled.EndsWith(suffix, StringComparison.Ordinal) || lines.ReadLine() != null)
            {
                throw new InvalidDataException("Git returned an invalid peeled HEAD.");
            }
            return ParserPrimitives.ParseObjectId(peeled.Substring(0, first.Length));
        }

        internal static string? ParseSymbolicHead(string output)
        {
            using var lines = new StringReader(output);
            var target = lines.ReadLine();
            return IsFullReference(target) && lines.ReadLine() == null ? target : null;
        }

        private static bool IsHeadReference(string? name) => name == "HEAD" || IsFullReference(name);

        private static bool IsFullReference(string? name) =>
            name != null && name.StartsWith("refs/", StringComparison.Ordinal) &&
            !name.EndsWith("/", StringComparison.Ordinal) && name.IndexOf('\0') < 0;
    }
}
