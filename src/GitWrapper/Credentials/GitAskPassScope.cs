using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GitWrapper.Credentials
{
    /// <summary>
    /// Creates a temporary GIT_ASKPASS script that reads credentials from process-scoped environment variables,
    /// avoiding writing secrets to disk or exposing them in command-line arguments.
    /// </summary>
    public sealed class GitAskPassScope : IDisposable
    {
        private const string UsernameEnvVar = "GITWRAPPER_ASKPASS_USERNAME";
        private const string PasswordEnvVar = "GITWRAPPER_ASKPASS_PASSWORD";

        public string ScriptPath { get; }

        private bool _disposed;

        private GitAskPassScope(string scriptPath)
        {
            ScriptPath = scriptPath;
        }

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
            var fileName = $"gitwrapper-askpass-{Guid.NewGuid():N}" + (isWindows ? ".cmd" : ".sh");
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
                    Arguments = $"700 \"{scriptPath}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                process?.WaitForExit(5000);
            }
            catch
            {
                // Best-effort permission setting on Unix platforms.
            }
        }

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
