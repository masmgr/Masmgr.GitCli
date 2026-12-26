using System;
using System.Collections.Generic;

namespace GitWrapper.Credentials
{
    /// <summary>
    /// Base class for credentials supplied to Git remote operations.
    /// </summary>
    public abstract class GitCredentials
    {
        internal abstract IDisposable? ApplyToEnvironment(IDictionary<string, string?> environment);
    }

    /// <summary>
    /// Credentials for HTTPS authentication (username/password or personal access token).
    /// Uses a temporary GIT_ASKPASS helper script so secrets are never passed on the command line.
    /// </summary>
    public sealed class UsernamePasswordCredentials : GitCredentials
    {
        public string Username { get; }

        public string Password { get; }

        public UsernamePasswordCredentials(string username, string password)
        {
            Username = username ?? throw new ArgumentNullException(nameof(username));
            Password = password ?? throw new ArgumentNullException(nameof(password));
        }

        internal override IDisposable? ApplyToEnvironment(IDictionary<string, string?> environment)
        {
            return GitAskPassScope.Create(Username, Password, environment);
        }
    }

    /// <summary>
    /// Credentials for SSH authentication using a specific private key file via GIT_SSH_COMMAND.
    /// </summary>
    public sealed class SshKeyCredentials : GitCredentials
    {
        public string PrivateKeyPath { get; }

        /// <summary>
        /// When false, sets StrictHostKeyChecking=no. Defaults to true for security.
        /// </summary>
        public bool StrictHostKeyChecking { get; }

        public string? KnownHostsFilePath { get; }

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

        internal override IDisposable? ApplyToEnvironment(IDictionary<string, string?> environment)
        {
            var escapedKey = EscapeSshArg(PrivateKeyPath);
            var cmd = $"ssh -i {escapedKey} -o IdentitiesOnly=yes -o BatchMode=yes";

            if (!StrictHostKeyChecking)
            {
                cmd += " -o StrictHostKeyChecking=no";
            }

            if (!string.IsNullOrWhiteSpace(KnownHostsFilePath))
            {
                cmd += $" -o UserKnownHostsFile={EscapeSshArg(KnownHostsFilePath!)}";
            }

            environment["GIT_SSH_COMMAND"] = cmd;
            return null;
        }

        private static string EscapeSshArg(string path)
        {
            // Normalize backslashes on Windows because OpenSSH in Git for Windows parses forward slashes cleanly.
            // Wrap in single quotes (escaping any embedded single quotes) to prevent shell expansion of $, `, etc.
            var normalized = path.Replace('\\', '/').Replace("'", "'\\''");
            return $"'{normalized}'";
        }
    }
}
