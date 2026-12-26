using System;
using System.IO;
using System.Runtime.InteropServices;
using GitWrapper.Exceptions;

namespace GitWrapper.Execution
{
    /// <summary>
    /// Resolves the path to the git executable.
    /// </summary>
    public static class GitExecutableResolver
    {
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

            var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            var candidateNames = isWindows
                ? new[] { "git.exe", "git.cmd", "git" }
                : new[] { "git" };

            var pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(pathEnv))
            {
                var dirs = pathEnv.Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var dir in dirs)
                {
                    var trimmed = dir.Trim().Trim('"');
                    if (string.IsNullOrEmpty(trimmed))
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
