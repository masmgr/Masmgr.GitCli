using System;
using System.Collections.Generic;

namespace GitWrapper.Models
{
    /// <summary>
    /// Represents a Git commit object.
    /// </summary>
    public sealed class Commit
    {
        public ObjectId Id { get; }

        public string Sha => Id.Sha;

        public IReadOnlyList<ObjectId> Parents { get; }

        public Signature Author { get; }

        public Signature Committer { get; }

        public string MessageShort { get; }

        public string Message { get; }

        public Commit(
            ObjectId id,
            IReadOnlyList<ObjectId> parents,
            Signature author,
            Signature committer,
            string messageShort,
            string message)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Parents = parents ?? throw new ArgumentNullException(nameof(parents));
            Author = author ?? throw new ArgumentNullException(nameof(author));
            Committer = committer ?? throw new ArgumentNullException(nameof(committer));
            MessageShort = messageShort ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public override string ToString() => $"{Id.ShortSha} {MessageShort}";
    }
}
