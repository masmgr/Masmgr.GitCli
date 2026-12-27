using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Represents a Git object identifier (SHA-1 or SHA-256 hexadecimal hash).
    /// </summary>
    public sealed class ObjectId : IEquatable<ObjectId>, ICommitReference
    {
        internal const int Sha1Length = 40;
        private const int Sha256Length = 64;
        private const int ShortShaLength = 7;

        internal static bool IsValidLength(int length) => length == Sha1Length || length == Sha256Length;

        /// <summary>Gets the normalized lowercase hexadecimal SHA string.</summary>
        public string Sha { get; }

        /// <summary>Gets the abbreviated 7-character SHA prefix.</summary>
        public string ShortSha => Sha.Substring(0, ShortShaLength);

        /// <summary>Initializes a new instance of <see cref="ObjectId"/>.</summary>
        /// <param name="sha">A 40-character (SHA-1) or 64-character (SHA-256) hexadecimal hash.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sha"/> is not a valid Git object ID.</exception>
        public ObjectId(string sha) : this(sha, validated: false)
        {
        }

        private ObjectId(string sha, bool validated)
        {
            if (validated)
            {
                Sha = sha;
                return;
            }

            if (string.IsNullOrWhiteSpace(sha))
            {
                throw new ArgumentException("ObjectId SHA cannot be null or whitespace.", nameof(sha));
            }

            var trimmed = sha.Trim().ToLowerInvariant();
            if (!IsValidLength(trimmed.Length))
            {
                throw new ArgumentException($"Invalid Git object ID length ({trimmed.Length}): '{sha}'.", nameof(sha));
            }

            if (!IsHex(trimmed))
            {
                throw new ArgumentException($"Invalid hex character in Git object ID: '{sha}'.", nameof(sha));
            }

            Sha = trimmed;
        }

        private static bool IsHex(string value)
        {
            foreach (var c in value)
            {
                if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f'))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Attempts to parse a hexadecimal string into an <see cref="ObjectId"/>.
        /// </summary>
        /// <param name="value">The candidate SHA string.</param>
        /// <param name="id">When this method returns <see langword="true"/>, contains the parsed <see cref="ObjectId"/>.</param>
        /// <returns><see langword="true"/> if parsing succeeded; otherwise <see langword="false"/>.</returns>
        public static bool TryParse(string? value, out ObjectId? id)
        {
            id = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var trimmed = value!.Trim().ToLowerInvariant();
            if (!IsValidLength(trimmed.Length) || !IsHex(trimmed))
            {
                return false;
            }

            id = new ObjectId(trimmed, validated: true);
            return true;
        }

        /// <inheritdoc />
        public bool Equals(ObjectId? other)
        {
            if (ReferenceEquals(null, other))
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return string.Equals(Sha, other.Sha, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public override bool Equals(object? obj) => Equals(obj as ObjectId);

        /// <inheritdoc />
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Sha);

        /// <inheritdoc />
        public override string ToString() => Sha;

        /// <summary>Determines whether two <see cref="ObjectId"/> instances are equal.</summary>
        public static bool operator ==(ObjectId? left, ObjectId? right) => Equals(left, right);

        /// <summary>Determines whether two <see cref="ObjectId"/> instances are not equal.</summary>
        public static bool operator !=(ObjectId? left, ObjectId? right) => !Equals(left, right);
    }
}
