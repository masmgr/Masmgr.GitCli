using System;

namespace GitWrapper.Models
{
    /// <summary>
    /// Represents a Git object identifier (SHA-1 or SHA-256 hex hash).
    /// </summary>
    public sealed class ObjectId : IEquatable<ObjectId>
    {
        public string Sha { get; }

        public string ShortSha => Sha.Length >= 7 ? Sha.Substring(0, 7) : Sha;

        public ObjectId(string sha)
        {
            if (string.IsNullOrWhiteSpace(sha))
            {
                throw new ArgumentException("ObjectId SHA cannot be null or whitespace.", nameof(sha));
            }

            var trimmed = sha.Trim().ToLowerInvariant();
            if (trimmed.Length != 40 && trimmed.Length != 64)
            {
                throw new ArgumentException($"Invalid Git object ID length ({trimmed.Length}): '{sha}'.", nameof(sha));
            }

            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                var isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!isHex)
                {
                    throw new ArgumentException($"Invalid hex character in Git object ID: '{sha}'.", nameof(sha));
                }
            }

            Sha = trimmed;
        }

        public static bool TryParse(string? value, out ObjectId? id)
        {
            id = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var trimmed = value!.Trim().ToLowerInvariant();
            if (trimmed.Length != 40 && trimmed.Length != 64)
            {
                return false;
            }

            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                var isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!isHex)
                {
                    return false;
                }
            }

            id = new ObjectId(trimmed);
            return true;
        }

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

        public override bool Equals(object? obj) => Equals(obj as ObjectId);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Sha);

        public override string ToString() => Sha;

        public static bool operator ==(ObjectId? left, ObjectId? right) => Equals(left, right);

        public static bool operator !=(ObjectId? left, ObjectId? right) => !Equals(left, right);
    }
}
