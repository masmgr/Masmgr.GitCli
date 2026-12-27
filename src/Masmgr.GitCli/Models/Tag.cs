using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Represents a lightweight or annotated Git tag.
    /// </summary>
    public sealed class Tag
    {
        /// <summary>Gets the short tag name (for example, <c>v1.0.0</c>).</summary>
        public string FriendlyName { get; }

        /// <summary>Gets the full reference name (for example, <c>refs/tags/v1.0.0</c>).</summary>
        public string CanonicalName { get; }

        /// <summary>Gets the object ID of the target commit (peeled for annotated tags).</summary>
        public ObjectId TargetId { get; }

        /// <summary>Gets the tag object ID for annotated tags, or <see langword="null"/> for lightweight tags.</summary>
        public ObjectId? TagObjectId { get; }

        /// <summary>Gets a value indicating whether this is an annotated tag.</summary>
        public bool IsAnnotated { get; }

        /// <summary>Gets the annotation message for annotated tags, or <see langword="null"/> for lightweight tags.</summary>
        public string? AnnotationMessage { get; }

        /// <summary>Gets the tagger signature for annotated tags, if available.</summary>
        public Signature? Tagger { get; }

        /// <summary>Initializes a new instance of <see cref="Tag"/>.</summary>
        public Tag(
            string friendlyName,
            string canonicalName,
            ObjectId targetId,
            bool isAnnotated = false,
            ObjectId? tagObjectId = null,
            string? annotationMessage = null,
            Signature? tagger = null)
        {
            FriendlyName = friendlyName ?? throw new ArgumentNullException(nameof(friendlyName));
            CanonicalName = canonicalName ?? throw new ArgumentNullException(nameof(canonicalName));
            TargetId = targetId ?? throw new ArgumentNullException(nameof(targetId));
            IsAnnotated = isAnnotated;
            TagObjectId = tagObjectId;
            AnnotationMessage = annotationMessage;
            Tagger = tagger;
        }

        /// <inheritdoc />
        public override string ToString() => FriendlyName;
    }
}
