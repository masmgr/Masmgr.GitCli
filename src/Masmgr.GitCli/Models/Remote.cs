using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Represents a configured Git remote.
    /// </summary>
    public sealed class Remote
    {
        /// <summary>Gets the remote name (for example, <c>origin</c>).</summary>
        public string Name { get; }

        /// <summary>Gets the fetch URL configured for this remote.</summary>
        public string Url { get; }

        /// <summary>Gets the push URL configured for this remote (defaults to <see cref="Url"/>).</summary>
        public string PushUrl { get; }

        /// <summary>Initializes a new instance of <see cref="Remote"/>.</summary>
        public Remote(string name, string url, string? pushUrl = null)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Url = url ?? string.Empty;
            PushUrl = string.IsNullOrEmpty(pushUrl) ? Url : pushUrl!;
        }

        /// <inheritdoc />
        public override string ToString() => $"{Name} ({Url})";
    }
}
