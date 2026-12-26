using System;

namespace GitWrapper.Models
{
    /// <summary>
    /// Represents a configured Git remote.
    /// </summary>
    public sealed class Remote
    {
        public string Name { get; }

        public string Url { get; }

        public string PushUrl { get; }

        public Remote(string name, string url, string? pushUrl = null)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Url = url ?? string.Empty;
            PushUrl = string.IsNullOrEmpty(pushUrl) ? Url : pushUrl!;
        }

        public override string ToString() => $"{Name} ({Url})";
    }
}
