using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Represents a Git stash entry (<c>stash@{Index}</c>).
    /// </summary>
    public sealed class Stash
    {
        /// <summary>Gets the zero-based stash index.</summary>
        public int Index { get; }

        /// <summary>Gets the commit object ID of the stash entry.</summary>
        public ObjectId Id { get; }

        /// <summary>Gets the stash description message.</summary>
        public string Message { get; }

        /// <summary>Gets the timestamp when the stash was created.</summary>
        public DateTimeOffset Date { get; }

        /// <summary>Gets the reflog selector (for example, <c>stash@{0}</c>).</summary>
        public string RefName => $"stash@{{{Index}}}";

        /// <summary>Initializes a new instance of <see cref="Stash"/>.</summary>
        public Stash(int index, ObjectId id, string message, DateTimeOffset date)
        {
            Index = index;
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Message = message ?? string.Empty;
            Date = date;
        }

        /// <inheritdoc />
        public override string ToString() => $"{RefName}: {Message}";
    }
}
