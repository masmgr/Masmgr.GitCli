using System;

namespace GitWrapper.Models
{
    /// <summary>
    /// Represents a lightweight or annotated Git tag.
    /// </summary>
    public sealed class Tag
    {
        public string FriendlyName { get; }

        public string CanonicalName { get; }

        public ObjectId TargetId { get; }

        public ObjectId? TagObjectId { get; }

        public bool IsAnnotated { get; }

        public string? AnnotationMessage { get; }

        public Signature? Tagger { get; }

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

        public override string ToString() => FriendlyName;
    }
}
