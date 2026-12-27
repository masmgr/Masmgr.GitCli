using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    /// <summary>
    /// Operations for reading and modifying Git configuration values.
    /// </summary>
    public sealed class ConfigOperations
    {
        private const int UnsetMissingOrAmbiguousExitCode = 5;

        private readonly GitRepositoryContext _context;

        internal ConfigOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        /// <summary>Builds a signature from effective user.name and user.email, or returns null if either is missing or blank.</summary>
        public async Task<Signature?> BuildSignatureAsync(DateTimeOffset when, CancellationToken cancellationToken = default)
        {
            var args = new[] { "config", "--null", "--get-regexp", "^user[.](name|email)$" };
            var result = await _context.QueryAsync(args, throwOnNonZeroExitCode: false, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.IsQuietMiss)
            {
                return null;
            }
            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            var entries = ConfigParser.ParseNullDelimited(result.StandardOutput);
            var name = entries.LastOrDefault(x => x.Key == "user.name")?.Value;
            var email = entries.LastOrDefault(x => x.Key == "user.email")?.Value;
            return string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(email)
                ? null
                : new Signature(name!, email!, when);
        }

        /// <summary>Synchronous wrapper for <see cref="BuildSignatureAsync"/>.</summary>
        public Signature? BuildSignature(DateTimeOffset when) =>
            SyncRunner.Run(() => BuildSignatureAsync(when));

        /// <summary>Gets a Git configuration value by key, or <see langword="null"/> if not set.</summary>
        public async Task<string?> GetAsync(
            string key,
            ConfigurationLevel? level = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(key, nameof(key), "Configuration key cannot be empty.");

            var args = new List<string> { "config" };
            AppendLevelFlag(args, level);
            args.Add("--null");
            args.Add("--get");
            args.Add(key);

            var result = await _context.QueryAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.IsQuietMiss)
            {
                return null;
            }

            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }

            return result.StandardOutput.TrimEnd('\0');
        }

        /// <summary>Synchronous wrapper for <see cref="GetAsync"/>.</summary>
        public string? Get(string key, ConfigurationLevel? level = null) =>
            SyncRunner.Run(() => GetAsync(key, level));

        /// <summary>Sets a Git configuration value at the specified scope level.</summary>
        public Task SetAsync(
            string key,
            string value,
            ConfigurationLevel level = ConfigurationLevel.Local,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(key, nameof(key), "Configuration key cannot be empty.");
            Guard.NotNull(value, nameof(value));

            var args = new List<string> { "config" };
            AppendLevelFlag(args, level);
            args.Add(key);
            args.Add(value);

            return _context.RunExclusiveAsync(args, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="SetAsync"/>.</summary>
        public void Set(string key, string value, ConfigurationLevel level = ConfigurationLevel.Local) =>
            SyncRunner.Run(() => SetAsync(key, value, level));

        /// <summary>Removes a Git configuration key at the specified scope level (idempotent if absent).</summary>
        public async Task UnsetAsync(
            string key,
            ConfigurationLevel level = ConfigurationLevel.Local,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(key, nameof(key), "Configuration key cannot be empty.");

            var args = new List<string> { "config" };
            AppendLevelFlag(args, level);
            args.Add("--unset");
            args.Add(key);

            using var lease = await _context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            var result = await lease.Context.RunExclusiveAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            // An unset can fail for multiple matches. Only an absent key is a no-op.
            if (result.ExitCode == UnsetMissingOrAmbiguousExitCode &&
                await new ConfigOperations(lease.Context).GetAsync(key, level, cancellationToken).ConfigureAwait(false) == null)
            {
                return;
            }

            if (!result.IsSuccess)
            {
                throw GitRepositoryContext.CreateClassifiedException(result, args);
            }
        }

        /// <summary>Synchronous wrapper for <see cref="UnsetAsync"/>.</summary>
        public void Unset(string key, ConfigurationLevel level = ConfigurationLevel.Local) =>
            SyncRunner.Run(() => UnsetAsync(key, level));

        /// <summary>Lists all Git configuration entries at the specified (or effective) scope level.</summary>
        public async Task<IReadOnlyList<ConfigurationEntry>> ListAsync(
            ConfigurationLevel? level = null,
            CancellationToken cancellationToken = default)
        {
            var args = new List<string> { "config" };
            AppendLevelFlag(args, level);
            args.Add("--list");
            args.Add("--null");

            var result = await _context.QueryAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return ConfigParser.ParseNullDelimited(result.StandardOutput, level);
        }

        /// <summary>Synchronous wrapper for <see cref="ListAsync"/>.</summary>
        public IReadOnlyList<ConfigurationEntry> List(ConfigurationLevel? level = null) =>
            SyncRunner.Run(() => ListAsync(level));

        private static void AppendLevelFlag(List<string> args, ConfigurationLevel? level)
        {
            if (!level.HasValue)
            {
                return;
            }

            switch (level.Value)
            {
                case ConfigurationLevel.Local:
                    args.Add("--local");
                    break;
                case ConfigurationLevel.Global:
                    args.Add("--global");
                    break;
                case ConfigurationLevel.System:
                    args.Add("--system");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(level), level, "Invalid configuration level.");
            }
        }
    }
}
