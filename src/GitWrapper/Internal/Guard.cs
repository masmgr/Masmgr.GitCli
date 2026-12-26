using System;

namespace GitWrapper.Internal
{
    /// <summary>
    /// Argument validation helpers for .NET Standard 2.0 (where ThrowIfNull / ThrowIfNullOrWhiteSpace are unavailable).
    /// </summary>
    internal static class Guard
    {
        public static string Operand(string? value, string paramName, string? message = null)
        {
            var operand = NotNullOrWhiteSpace(value, paramName, message);
            if (operand.StartsWith("-", StringComparison.Ordinal) || operand.IndexOf('\0') >= 0)
            {
                throw new ArgumentException("Expected a Git operand without a leading dash or NUL.", paramName);
            }

            return operand;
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

            return value!;
        }
    }
}
