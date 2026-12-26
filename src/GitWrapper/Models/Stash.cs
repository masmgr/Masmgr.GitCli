using System;

namespace GitWrapper.Models
{
    /// <summary>
    /// Represents a Git stash entry (stash@{Index}).
    /// </summary>
    public sealed class Stash
    {
        public int Index { get; }

        public ObjectId Id { get; }

        public string Message { get; }

        public DateTimeOffset Date { get; }

        public string RefName => $"stash@{{{Index}}}";

        public Stash(int index, ObjectId id, string message, DateTimeOffset date)
        {
            Index = index;
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Message = message ?? string.Empty;
            Date = date;
        }

        public override string ToString() => $"{RefName}: {Message}";
    }
}
