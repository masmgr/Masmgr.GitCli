using System;
using System.Collections.Generic;

namespace Masmgr.GitCli.Internal
{
    /// <summary>
    /// Argument validation helpers for .NET Standard 2.0 (where ThrowIfNull / ThrowIfNullOrWhiteSpace are unavailable).
    /// </summary>
    internal static class Guard
    {
        public static string Operand(string? value, string paramName, string? message = null)
        {
            var operand = NotNullOrWhiteSpace(value, paramName, message);
            if (operand.StartsWith("-", StringComparison.Ordinal))
            {
                throw new ArgumentException("Expected a Git operand without a leading dash.", paramName);
            }

            return operand;
        }

        // Only null selects Git's default revision. A blank target is usually a caller error.
        internal static string? OptionalOperand(string? value, string paramName) =>
            value == null ? null : Operand(value, paramName);

        // A NUL can truncate an argument at the process or batch protocol boundary.
        // Empty arguments are valid for raw commands and configuration values.
        internal static string Argument(string? value, string paramName)
        {
            if (value == null || value.IndexOf('\0') >= 0)
            {
                throw new ArgumentException("Git arguments cannot be null or contain NUL.", paramName);
            }
            return value;
        }

        // Paths after "--" can start with a dash. Literal and pathspec semantics
        // are selected by the caller, independently of this validation.
        internal static string FilePath(string? path, string paramName) =>
            NotNullOrWhiteSpace(path, paramName, "Path cannot be empty.");

        internal static List<string> Paths(IEnumerable<string> paths, string paramName)
        {
            var result = new List<string>();
            foreach (var path in NotNull(paths, paramName))
            {
                result.Add(FilePath(path, paramName));
            }
            return result;
        }

        // Omitting a filter in a Git command would silently select the entire tree.
        internal static List<string> PathSpecs(IEnumerable<string> paths, string paramName)
        {
            var result = Paths(paths, paramName);
            return result.Count == 0
                ? throw new ArgumentException("Specify at least one pathspec or omit the filter.", paramName)
                : result;
        }

        internal static void NonNegative(int? value, string paramName)
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(paramName, value, "Value must be non-negative.");
            }
        }

        internal static void Positive(int? value, string paramName)
        {
            if (value <= 0)
            {
                throw new ArgumentOutOfRangeException(paramName, value, "Value must be positive.");
            }
        }

        public static T NotNull<T>(T value, string paramName)
            where T : class
        {
            return value ?? throw new ArgumentNullException(paramName);
        }

        public static string NotNullOrWhiteSpace(string? value, string paramName, string? message = null)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException(message ?? $"{paramName} cannot be empty.", paramName);
            }

            return Argument(value, paramName);
        }
    }
}
