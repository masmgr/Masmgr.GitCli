using System;
using System.Collections.Generic;
#if !NET10_0_OR_GREATER
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
#endif
using System.IO;
using System.Text;

namespace Masmgr.GitCli.Credentials
{
    /// <summary>
    /// Creates a temporary GIT_ASKPASS script that reads credentials from process-scoped environment variables,
    /// avoiding writing secrets to disk or exposing them in command-line arguments.
    /// </summary>
    public sealed class GitAskPassScope : IDisposable
    {
        private const string UsernameEnvVar = "MASMGR_GITCLI_ASKPASS_USERNAME";
        private const string PasswordEnvVar = "MASMGR_GITCLI_ASKPASS_PASSWORD";

        /// <summary>Gets the shell script path for Git to invoke, including on Git for Windows.</summary>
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

            var scriptPath = Path.Combine(Path.GetTempPath(), $"masmgr-gitcli-askpass-{Guid.NewGuid():N}.sh");
            var scope = new GitAskPassScope(scriptPath);
            var file = CreateScript(scriptPath);
            try
            {
                using (file)
                {
#if !NET10_0_OR_GREATER
                    if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && SetOwnerPermissions(file.SafeFileHandle, 0x1C0) != 0)
                    {
                        throw new IOException("Could not set askpass permissions to 0700.", new Win32Exception(Marshal.GetLastWin32Error()));
                    }
#endif
                    // Git for Windows honors the shebang. The prompt is data, never cmd.exe source.
                    using var writer = new StreamWriter(file, new UTF8Encoding(false));
                    writer.Write(
                        "#!/bin/sh\n" +
                        "case \"$1\" in\n" +
                        $"  [Uu]sername\\ for\\ *) printf '%s\\n' \"${UsernameEnvVar}\" ;;\n" +
                        $"  [Pp]assword\\ for\\ *) printf '%s\\n' \"${PasswordEnvVar}\" ;;\n" +
                        "  *) exit 1 ;;\nesac\n");
                }

                environment["GIT_ASKPASS"] = scriptPath;
                environment["SSH_ASKPASS"] = scriptPath;
                environment["GIT_TERMINAL_PROMPT"] = "0";
                environment[UsernameEnvVar] = username;
                environment[PasswordEnvVar] = password;
                return scope;
            }
            catch
            {
                scope.Dispose();
                throw;
            }
        }

        private static FileStream CreateScript(string path)
        {
#if NET10_0_OR_GREATER
            if (!OperatingSystem.IsWindows())
            {
                return new FileStream(path, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                });
            }
#endif
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }

#if !NET10_0_OR_GREATER
        // Set the mode on the open file before writing, without a second path lookup.
        [DllImport("libc", EntryPoint = "fchmod", SetLastError = true)]
        private static extern int SetOwnerPermissions(SafeFileHandle handle, uint mode);
#endif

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
