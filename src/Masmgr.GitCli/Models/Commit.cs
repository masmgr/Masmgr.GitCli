using System;
using System.Collections.Generic;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Represents a Git commit object.
    /// </summary>
    public sealed class Commit : ICommitReference
    {
        /// <summary>Gets the commit object identifier.</summary>
        public ObjectId Id { get; }

        /// <summary>Gets the lowercase hexadecimal SHA string of the commit.</summary>
        public string Sha => Id.Sha;

        /// <summary>Gets the list of parent commit IDs (empty for root commits, 2+ for merge commits).</summary>
        public IReadOnlyList<ObjectId> Parents { get; }

        /// <summary>Gets the author signature and timestamp.</summary>
        public Signature Author { get; }

        /// <summary>Gets the committer signature and timestamp.</summary>
        public Signature Committer { get; }

        /// <summary>Gets the first line (subject) of the commit message.</summary>
        public string MessageShort { get; }

        /// <summary>Gets the full commit message, including the subject, body and trailing newlines.</summary>
        public string Message { get; }

        /// <summary>Initializes a new instance of <see cref="Commit"/>.</summary>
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

        /// <inheritdoc />
        public override string ToString() => $"{Id.ShortSha} {MessageShort}";
    }
}
