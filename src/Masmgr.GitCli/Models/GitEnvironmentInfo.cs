using System;

namespace Masmgr.GitCli.Models
{
    /// <summary>Describes the Git CLI used by the configured command executor.</summary>
    public sealed class GitEnvironmentInfo
    {
        internal static Version MinimumSupportedVersion { get; } = new Version(2, 23);

        internal GitEnvironmentInfo(string? executablePath, Version version)
        {
            ExecutablePath = executablePath;
            Version = version;
        }

        /// <summary>Gets the absolute Git executable path, or null for a custom executor with no known path.</summary>
        public string? ExecutablePath { get; }

        /// <summary>Gets the Git version without platform or vendor suffixes.</summary>
        public Version Version { get; }

        /// <summary>Gets whether Git meets the minimum version for core operations.</summary>
        public bool IsSupported => Version >= MinimumSupportedVersion;
    }
}
