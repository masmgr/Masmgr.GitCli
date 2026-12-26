using System;

namespace GitWrapper.Models
{
    /// <summary>
    /// Configuration scope level.
    /// Aligned with LibGit2Sharp.ConfigurationLevel.
    /// </summary>
    public enum ConfigurationLevel
    {
        Local,
        Global,
        System
    }

    /// <summary>
    /// Represents a single Git configuration key-value entry.
    /// </summary>
    public sealed class ConfigurationEntry
    {
        public string Key { get; }

        public string Value { get; }

        public ConfigurationLevel? Level { get; }

        public ConfigurationEntry(string key, string value, ConfigurationLevel? level = null)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            Value = value ?? string.Empty;
            Level = level;
        }

        public override string ToString() => $"{Key}={Value}";
    }
}
