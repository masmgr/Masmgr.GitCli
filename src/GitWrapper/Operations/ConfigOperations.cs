using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
{
    /// <summary>
    /// Operations for reading and modifying Git configuration values.
    /// </summary>
    public sealed class ConfigOperations
    {
        private readonly GitRepositoryContext _context;

        internal ConfigOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        public async Task<string?> GetAsync(
            string key,
            ConfigurationLevel? level = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Configuration key cannot be empty.", nameof(key));
            }

            var args = new List<string> { "config" };
            AppendLevelFlag(args, level);
            args.Add("--get");
            args.Add(key);

            var result = await _context.RunAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            // Exit code 1 means key was not found.
            if (result.ExitCode == 1)
            {
                return null;
            }

            if (!result.IsSuccess)
            {
                throw Exceptions.GitExceptionClassifier.Classify(
                    result.ExitCode,
                    result.StandardOutput,
                    result.StandardError,
                    "git " + string.Join(" ", args));
            }

            return result.StandardOutput.TrimEnd('\r', '\n');
        }

        public string? Get(string key, ConfigurationLevel? level = null) =>
            SyncRunner.Run(() => GetAsync(key, level));

        public Task SetAsync(
            string key,
            string value,
            ConfigurationLevel level = ConfigurationLevel.Local,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Configuration key cannot be empty.", nameof(key));
            }

            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            var args = new List<string> { "config" };
            AppendLevelFlag(args, level);
            args.Add(key);
            args.Add(value);

            return _context.RunAsync(args, cancellationToken: cancellationToken);
        }

        public void Set(string key, string value, ConfigurationLevel level = ConfigurationLevel.Local) =>
            SyncRunner.Run(() => SetAsync(key, value, level));

        public async Task UnsetAsync(
            string key,
            ConfigurationLevel level = ConfigurationLevel.Local,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Configuration key cannot be empty.", nameof(key));
            }

            var args = new List<string> { "config" };
            AppendLevelFlag(args, level);
            args.Add("--unset");
            args.Add(key);

            var result = await _context.RunAsync(
                args,
                throwOnNonZeroExitCode: false,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            // Exit code 5 means key was not present — treat Unset as idempotent.
            if (!result.IsSuccess && result.ExitCode != 5)
            {
                throw Exceptions.GitExceptionClassifier.Classify(
                    result.ExitCode,
                    result.StandardOutput,
                    result.StandardError,
                    "git " + string.Join(" ", args));
            }
        }

        public void Unset(string key, ConfigurationLevel level = ConfigurationLevel.Local) =>
            SyncRunner.Run(() => UnsetAsync(key, level));

        public async Task<IReadOnlyList<ConfigurationEntry>> ListAsync(
            ConfigurationLevel? level = null,
            CancellationToken cancellationToken = default)
        {
            var args = new List<string> { "config" };
            AppendLevelFlag(args, level);
            args.Add("--list");
            args.Add("--null");

            var result = await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return ConfigParser.ParseNullDelimited(result.StandardOutput, level);
        }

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
            }
        }
    }
}
