using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Represents a Git author, committer, or tagger identity with timestamp.
    /// Equivalent to <c>LibGit2Sharp.Signature</c>.
    /// </summary>
    public sealed class Signature : IEquatable<Signature>
    {
        /// <summary>Gets the display name.</summary>
        public string Name { get; }

        /// <summary>Gets the email address.</summary>
        public string Email { get; }

        /// <summary>Gets the timestamp with UTC offset.</summary>
        public DateTimeOffset When { get; }

        /// <summary>Initializes a new instance of <see cref="Signature"/>.</summary>
        public Signature(string name, string email, DateTimeOffset when)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Email = email ?? throw new ArgumentNullException(nameof(email));
            When = when;
        }

        /// <inheritdoc />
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

        /// <inheritdoc />
        public override bool Equals(object? obj) => Equals(obj as Signature);

        /// <inheritdoc />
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

        /// <inheritdoc />
        public override string ToString() => $"{Name} <{Email}> {When:O}";
    }
}
