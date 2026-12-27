using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>Lightweight commit information without message body or parent list.</summary>
    public sealed class CommitSummary : ICommitReference
    {
        internal CommitSummary(ObjectId id, string subject, string authorName, DateTimeOffset authorDate)
        {
            Id = id;
            Subject = subject;
            AuthorName = authorName;
            AuthorDate = authorDate;
        }

        /// <summary>Gets the commit ID.</summary>
        public ObjectId Id { get; }
        /// <inheritdoc />
        public string Sha => Id.Sha;
        /// <summary>Gets the commit subject.</summary>
        public string Subject { get; }
        /// <summary>Gets the author name.</summary>
        public string AuthorName { get; }
        /// <summary>Gets the author timestamp with its original offset.</summary>
        public DateTimeOffset AuthorDate { get; }
    }
}
