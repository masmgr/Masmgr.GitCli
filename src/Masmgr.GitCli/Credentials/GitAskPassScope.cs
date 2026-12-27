using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Masmgr.GitCli.Credentials
{
    /// <summary>
    /// Creates a temporary GIT_ASKPASS script that reads credentials from process-scoped environment variables,
    /// avoiding writing secrets to disk or exposing them in command-line arguments.
    /// </summary>
    public sealed class GitAskPassScope : IDisposable
    {
        private const int ChmodTimeoutMilliseconds = 5000;
        private const string OwnerOnlyPermissions = "700";

        private const string UsernameEnvVar = "MASMGR_GITCLI_ASKPASS_USERNAME";
        private const string PasswordEnvVar = "MASMGR_GITCLI_ASKPASS_PASSWORD";

        /// <summary>Gets the file path of the temporary askpass helper script.</summary>
        public string ScriptPath { get; }

        private bool _disposed;

        private GitAskPassScope(string scriptPath)
        {
            ScriptPath = scriptPath;
        }

        /// <summary>
        /// Creates a temporary askpass script and registers the required environment variables.
        /// </summary>
        /// <param name="username">The username to return for username prompts.</param>
        /// <param name="password">The password or token to return for password prompts.</param>
        /// <param name="environment">The child process environment dictionary to populate.</param>
        /// <returns>A disposable scope that deletes the temporary script when disposed.</returns>
        public static GitAskPassScope Create(
            string username,
            string password,
            IDictionary<string, string?> environment)
        {
            if (environment == null)
            {
                throw new ArgumentNullException(nameof(environment));
            }

            var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
            var fileName = $"masmgr-gitcli-askpass-{Guid.NewGuid():N}" + (isWindows ? ".cmd" : ".sh");
            var scriptPath = Path.Combine(Path.GetTempPath(), fileName);

            if (isWindows)
            {
                // Git invokes GIT_ASKPASS with a prompt argument like "Username for 'https://...':" or "Password for 'https://...':"
                // Using `echo(!VAR!` under delayed expansion safely prints values containing &, |, <, >, !, %, quotes, or empty strings.
                var content =
                    "@echo off\r\n" +
                    "setlocal enabledelayedexpansion\r\n" +
                    "set \"PROMPT_ARG=%~1\"\r\n" +
                    "echo(\"!PROMPT_ARG!\" | findstr /I \"username\" >nul\r\n" +
                    "if %ERRORLEVEL%==0 (\r\n" +
                    $"  echo(!{UsernameEnvVar}!\r\n" +
                    ") else (\r\n" +
                    $"  echo(!{PasswordEnvVar}!\r\n" +
                    ")\r\n";

                File.WriteAllText(scriptPath, content, new UTF8Encoding(false));
            }
            else
            {
                var content =
                    "#!/bin/sh\n" +
                    "case \"$1\" in\n" +
                    $"  *[Uu]sername*) printf '%s\\n' \"${UsernameEnvVar}\" ;;\n" +
                    $"  *) printf '%s\\n' \"${PasswordEnvVar}\" ;;\n" +
                    "esac\n";

                File.WriteAllText(scriptPath, content, new UTF8Encoding(false));
                TrySetUnixExecutablePermission(scriptPath);
            }

            environment["GIT_ASKPASS"] = scriptPath;
            environment["SSH_ASKPASS"] = scriptPath;
            environment["GIT_TERMINAL_PROMPT"] = "0";
            environment[UsernameEnvVar] = username;
            environment[PasswordEnvVar] = password;

            return new GitAskPassScope(scriptPath);
        }

        [ExcludeFromCodeCoverage]
        private static void TrySetUnixExecutablePermission(string scriptPath)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "chmod",
                    Arguments = $"{OwnerOnlyPermissions} \"{scriptPath}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                process?.WaitForExit(ChmodTimeoutMilliseconds);
            }
            catch
            {
                // Best-effort permission setting on Unix platforms.
            }
        }

        /// <summary>Deletes the temporary askpass script from disk.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                if (File.Exists(ScriptPath))
                {
                    File.Delete(ScriptPath);
                }
            }
            catch
            {
                // Best-effort cleanup of temporary script file.
            }
        }
    }
}
