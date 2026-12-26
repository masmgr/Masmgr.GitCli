using System;

namespace GitWrapper.Models
{
    /// <summary>
    /// Represents a Git author, committer, or tagger identity with timestamp.
    /// Equivalent to LibGit2Sharp.Signature.
    /// </summary>
    public sealed class Signature : IEquatable<Signature>
    {
        public string Name { get; }

        public string Email { get; }

        public DateTimeOffset When { get; }

        public Signature(string name, string email, DateTimeOffset when)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Email = email ?? throw new ArgumentNullException(nameof(email));
            When = when;
        }

        public bool Equals(Signature? other)
        {
            if (ReferenceEquals(null, other))
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return string.Equals(Name, other.Name, StringComparison.Ordinal) &&
                   string.Equals(Email, other.Email, StringComparison.Ordinal) &&
                   When.Equals(other.When);
        }

        public override bool Equals(object? obj) => Equals(obj as Signature);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(Name);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(Email);
                hash = (hash * 31) + When.GetHashCode();
                return hash;
            }
        }

        public override string ToString() => $"{Name} <{Email}> {When:O}";
    }
}
