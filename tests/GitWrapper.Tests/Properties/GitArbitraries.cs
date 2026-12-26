using System;
using System.Linq;
using FsCheck;
using FsCheck.Fluent;

namespace GitWrapper.Tests.Properties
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

    public sealed class GitRelativePath
    {
        public string Value { get; }

        public GitRelativePath(string value)
        {
            Value = value;
        }

        public override string ToString() => Value;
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

        private static readonly string[] PathSegments =
        {
            "src", "docs", "tests", "日本語フォルダ", "my dir", "file.cs",
            "README.md", "日本語 ファイル.txt", "a-b_c.v1", "space name.json"
        };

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

        public static Arbitrary<GitRelativePath> GitRelativePath() =>
            Gen.Choose(1, 4)
               .SelectMany(depth => Gen.Elements(PathSegments).ArrayOf(depth))
               .Select(segments => new GitRelativePath(string.Join("/", segments)))
               .ToArbitrary();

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
