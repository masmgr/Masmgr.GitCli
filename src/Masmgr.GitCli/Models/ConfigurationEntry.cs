using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>
    /// Configuration scope level aligned with <c>LibGit2Sharp.ConfigurationLevel</c>.
    /// </summary>
    public enum ConfigurationLevel
    {
        /// <summary>Repository-local configuration (<c>.git/config</c>).</summary>
        Local,

        /// <summary>User-global configuration (<c>~/.gitconfig</c>).</summary>
        Global,

        /// <summary>System-wide configuration.</summary>
        System
    }

    /// <summary>
    /// Represents a single Git configuration key-value entry.
    /// </summary>
    public sealed class ConfigurationEntry
    {
        /// <summary>Gets the configuration key (for example, <c>user.name</c>).</summary>
        public string Key { get; }

        /// <summary>Gets the configuration value.</summary>
        public string Value { get; }

        /// <summary>Gets the configuration scope level, if known.</summary>
        public ConfigurationLevel? Level { get; }

        /// <summary>Initializes a new instance of <see cref="ConfigurationEntry"/>.</summary>
        public ConfigurationEntry(string key, string value, ConfigurationLevel? level = null)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            Value = value ?? string.Empty;
            Level = level;
        }

        /// <inheritdoc />
        public override string ToString() => $"{Key}={Value}";
    }
}
