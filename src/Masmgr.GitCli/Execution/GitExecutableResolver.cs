using System;
using System.IO;
using System.Runtime.InteropServices;
using Masmgr.GitCli.Exceptions;

namespace Masmgr.GitCli.Execution
{
    /// <summary>
    /// Resolves the path to the git executable.
    /// </summary>
    public static class GitExecutableResolver
    {
        /// <summary>
        /// Resolves the full path to the <c>git</c> executable from an explicit path, <c>PATH</c>, or standard install locations.
        /// </summary>
        /// <param name="explicitPath">Optional explicit path to the <c>git</c> executable.</param>
        /// <returns>The resolved path to the <c>git</c> executable.</returns>
        /// <exception cref="GitNotFoundException">Thrown when <c>git</c> cannot be found.</exception>
        public static string Resolve(string? explicitPath = null)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                if (!File.Exists(explicitPath))
                {
                    throw new GitNotFoundException($"Specified git executable was not found: '{explicitPath}'.");
                }

                return explicitPath!;
            }

            return ResolveFromPath(Environment.GetEnvironmentVariable("PATH"));
        }

        internal static string ResolveFromPath(string? pathEnv)
        {
            var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            var candidateNames = isWindows
                ? new[] { "git.exe", "git.cmd", "git" }
                : new[] { "git" };

            var invalidChars = Path.GetInvalidPathChars();
            if (pathEnv != null && pathEnv.Length > 0)
            {
                var dirs = pathEnv.Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var dir in dirs)
                {
                    var trimmed = dir.Trim().Trim('"');
                    if (string.IsNullOrEmpty(trimmed) || trimmed.IndexOfAny(invalidChars) >= 0)
                    {
                        continue;
                    }

                    foreach (var name in candidateNames)
                    {
                        var fullPath = Path.Combine(trimmed, name);
                        if (File.Exists(fullPath))
                        {
                            return fullPath;
                        }
                    }
                }
            }

            if (isWindows)
            {
                var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                var defaultWinPath = Path.Combine(programFiles, "Git", "cmd", "git.exe");
                if (File.Exists(defaultWinPath))
                {
                    return defaultWinPath;
                }
            }

            throw new GitNotFoundException(
                "Could not locate the 'git' executable on PATH. Please install Git or specify GitExecutablePath in GitRepositoryOptions.");
        }
    }
}
