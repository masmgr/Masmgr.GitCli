using System;
using System.Linq;
using FsCheck;
using FsCheck.Fluent;

namespace Masmgr.GitCli.Tests.Properties
{
    public sealed class ValidSha1
    {
        public string Value { get; }

        public ValidSha1(string value)
        {
            Value = value;
        }

        public override string ToString() => Value;
    }

    public sealed class ValidSha256
    {
        public string Value { get; }

        public ValidSha256(string value)
        {
            Value = value;
        }

        public override string ToString() => Value;
    }

    public sealed class DamagedObjectId(string original, string damaged)
    {
        public string Original { get; } = original;
        public string Damaged { get; } = damaged;

        public override string ToString() => $"{Original} -> {Damaged}";
    }

    public sealed class GitRelativePath
    {
        public string Value { get; }

        public GitRelativePath(string value)
        {
            Value = value;
        }

        public override string ToString() => Value;
    }

    // Paths in -z records can contain tabs and line breaks, even on hosts that reject those names.
    public sealed class NullDelimitedPath(string value)
    {
        public string Value { get; } = value;

        public override string ToString() => Value.Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
    }

    public sealed class SingleLineText
    {
        public string Value { get; }

        public SingleLineText(string value)
        {
            Value = value;
        }

        public override string ToString() => Value;
    }

    public sealed class MultilineMessage
    {
        public string Subject { get; }

        public string FullMessage { get; }

        public MultilineMessage(string subject, string fullMessage)
        {
            Subject = subject;
            FullMessage = fullMessage;
        }

        public override string ToString() => Subject;
    }

    public static class GitArbitraries
    {
        private static readonly char[] HexChars = "0123456789abcdefABCDEF".ToCharArray();

        private static readonly string[] PortableSegments =
        {
            "src", "docs", "tests", "日本語フォルダ", "my dir", "file.cs",
            "README.md", "日本語 ファイル.txt", "a-b_c.v1", "space name.json",
            "-leading", "file[1].txt", "(draft)", "O'Brien", "\u3000leading", "trailing\u3000", "non\u00a0breaking"
        };

        private static readonly string[] NullDelimitedSegments = PortableSegments.Concat(new[]
        {
            " leading", "trailing ", ":(glob)*", ":(literal)name", "a?b", "*.cs",
            "\tstart", "tab\tname", "end\t", "\nstart", "line\nbreak", "return\rname", "end\r", "crlf\r\nname"
        }).ToArray();

        private static readonly string[] TextTokens =
        {
            "alpha", "beta", "日本語テスト", "fix: bug #123", "feat(core): add API",
            "with spaces", "quotes \"and\" 'single'", "slash/backslash\\test", "記号!@#$%^&*()"
        };

        public static Arbitrary<ValidSha1> ValidSha1() =>
            Gen.Elements(HexChars)
               .ArrayOf(40)
               .Select(chars => new ValidSha1(new string(chars)))
               .ToArbitrary();

        public static Arbitrary<ValidSha256> ValidSha256() =>
            Gen.Elements(HexChars)
               .ArrayOf(64)
               .Select(chars => new ValidSha256(new string(chars)))
               .ToArbitrary();

        // Keep the surrounding Git record valid and damage exactly one hex digit.
        public static Arbitrary<DamagedObjectId> DamagedObjectId() =>
            (from width in Gen.Elements(40, 64)
             from digits in Gen.Elements(HexChars).ArrayOf(width)
             from index in Gen.Choose(0, width - 1)
             from replacement in Gen.Elements("", "g")
             let original = new string(digits).ToLowerInvariant()
             select new DamagedObjectId(original, original.Remove(index, 1).Insert(index, replacement)))
            .ToArbitrary();

        private static Gen<string> RelativePath(string[] segments) =>
            Gen.Choose(1, 4)
               .SelectMany(depth => Gen.Elements(segments).ArrayOf(depth))
               .Select(parts => string.Join("/", parts));

        public static Arbitrary<GitRelativePath> GitRelativePath() =>
            RelativePath(PortableSegments).Select(path => new GitRelativePath(path)).ToArbitrary();

        public static Arbitrary<NullDelimitedPath> NullDelimitedPath() =>
            RelativePath(NullDelimitedSegments).Select(path => new NullDelimitedPath(path)).ToArbitrary();

        public static Arbitrary<SingleLineText> SingleLineText() =>
            Gen.Choose(1, 3)
               .SelectMany(count => Gen.Elements(TextTokens).ArrayOf(count))
               .Select(parts => new SingleLineText(string.Join(" ", parts)))
               .ToArbitrary();

        public static Arbitrary<MultilineMessage> MultilineMessage() =>
            Gen.Choose(1, 4)
               .SelectMany(lineCount => Gen.Elements(TextTokens).ArrayOf(lineCount))
               .Select(lines =>
               {
                   var subject = lines[0];
                   var full = string.Join("\n", lines);
                   return new MultilineMessage(subject, full);
               })
               .ToArbitrary();
    }
}
