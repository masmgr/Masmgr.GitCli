using System;
using System.Collections.Generic;

namespace Masmgr.GitCli.Credentials
{
    /// <summary>
    /// Base class for credentials supplied to Git remote operations.
    /// </summary>
    public abstract class GitCredentials
    {
        internal abstract void ApplyToEnvironment(IDictionary<string, string?> environment);
    }

    /// <summary>
    /// Credentials for HTTPS authentication (username/password or personal access token).
    /// Uses a command-scoped HTTP credential helper restricted to the target origin.
    /// </summary>
    public sealed class UsernamePasswordCredentials : GitCredentials
    {
        /// <summary>Gets the username used for HTTPS authentication.</summary>
        public string Username { get; }

        /// <summary>Gets the password or personal access token used for HTTPS authentication.</summary>
        public string Password { get; }

        /// <summary>
        /// Initializes a new instance of <see cref="UsernamePasswordCredentials"/>.
        /// </summary>
        /// <param name="username">The username or token label (e.g. <c>x-access-token</c>).</param>
        /// <param name="password">The password or personal access token.</param>
        public UsernamePasswordCredentials(string username, string password)
        {
            Username = username ?? throw new ArgumentNullException(nameof(username));
            Password = password ?? throw new ArgumentNullException(nameof(password));
        }

        internal override void ApplyToEnvironment(IDictionary<string, string?> environment)
        {
            environment["GIT_ASKPASS"] = "";
            environment["SSH_ASKPASS"] = "";
            if (environment.ContainsKey("MASMGR_HTTP_ORIGIN"))
            {
                environment["MASMGR_HTTP_USER"] = Username;
                environment["MASMGR_HTTP_PASSWORD"] = Password;
            }
        }
    }

    /// <summary>
    /// Credentials for SSH authentication using a specific private key file via <c>GIT_SSH_COMMAND</c>.
    /// </summary>
    public sealed class SshKeyCredentials : GitCredentials
    {
        /// <summary>Gets the path to the SSH private key file.</summary>
        public string PrivateKeyPath { get; }

        /// <summary>
        /// Gets a value indicating whether strict host key checking is enabled.
        /// When <see langword="false"/>, sets <c>StrictHostKeyChecking=no</c>. Defaults to <see langword="true"/>.
        /// </summary>
        public bool StrictHostKeyChecking { get; }

        /// <summary>Gets the optional path to a custom <c>known_hosts</c> file.</summary>
        public string? KnownHostsFilePath { get; }

        /// <summary>
        /// Initializes a new instance of <see cref="SshKeyCredentials"/>.
        /// </summary>
        /// <param name="privateKeyPath">Path to the SSH private key file.</param>
        /// <param name="strictHostKeyChecking">Whether to enforce SSH host key verification.</param>
        /// <param name="knownHostsFilePath">Optional custom <c>UserKnownHostsFile</c> path.</param>
        public SshKeyCredentials(
            string privateKeyPath,
            bool strictHostKeyChecking = true,
            string? knownHostsFilePath = null)
        {
            if (string.IsNullOrWhiteSpace(privateKeyPath))
            {
                throw new ArgumentException("Private key path cannot be empty.", nameof(privateKeyPath));
            }

            PrivateKeyPath = privateKeyPath;
            StrictHostKeyChecking = strictHostKeyChecking;
            KnownHostsFilePath = knownHostsFilePath;
        }

        internal override void ApplyToEnvironment(IDictionary<string, string?> environment)
        {
            var escapedKey = EscapeSshArg(PrivateKeyPath);
            var cmd = $"ssh -i {escapedKey} -o IdentitiesOnly=yes -o BatchMode=yes";

            if (!StrictHostKeyChecking)
            {
                cmd += " -o StrictHostKeyChecking=no";
            }

            if (!string.IsNullOrWhiteSpace(KnownHostsFilePath))
            {
                cmd += $" -o UserKnownHostsFile={EscapeSshArg(KnownHostsFilePath!, quoteValue: true)}";
            }

            environment["GIT_SSH_COMMAND"] = cmd;
        }

        private static string EscapeSshArg(string path, bool quoteValue = false)
        {
            // Normalize backslashes on Windows because OpenSSH in Git for Windows parses forward slashes cleanly.
            // Wrap in single quotes (escaping any embedded single quotes) to prevent shell expansion of $, `, etc.
            var normalized = path.Replace('\\', '/').Replace("'", "'\\''");
            if (quoteValue)
            {
                // OpenSSH parses the option again after the shell removes its quotes.
                normalized = "\"" + normalized.Replace("\"", "\\\"") + "\"";
            }
            return $"'{normalized}'";
        }
    }
}
