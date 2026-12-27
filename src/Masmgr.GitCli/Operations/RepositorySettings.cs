using System;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Operations
{
    // One snapshot per open, init or clone, independent of the location found by Git.
    internal sealed class RepositorySettings
    {
        private readonly long? _maxBlobSizeBytes;
        private readonly long? _maxBatchSizeBytes;

        internal IGitCommandExecutor Executor { get; }
        internal GitCredentials? DefaultCredentials { get; }
        internal int MaxConcurrentReads { get; }

        internal RepositorySettings(GitRepositoryOptions? options = null)
        {
            var maxConcurrentReads = options?.MaxConcurrentReads ?? GitRepositoryOptions.DefaultMaxConcurrentReads;
            var maxBlobSizeBytes = options?.MaxBlobSizeBytes;
            var maxBatchSizeBytes = options?.MaxBatchSizeBytes;

            Guard.Positive(maxConcurrentReads, nameof(maxConcurrentReads));
            MaxConcurrentReads = maxConcurrentReads;
            _maxBlobSizeBytes = ValidateLimit(maxBlobSizeBytes, nameof(maxBlobSizeBytes));
            _maxBatchSizeBytes = ValidateLimit(maxBatchSizeBytes, nameof(maxBatchSizeBytes));

            DefaultCredentials = options?.DefaultCredentials;
            Executor = GitExecutorFactory.Create(options);
        }

        private static long? ValidateLimit(long? value, string paramName) =>
            value < 0 ? throw new ArgumentOutOfRangeException(paramName) : value;

        internal BlobReadBudget CreateReadBudget(bool batch) =>
            new BlobReadBudget(_maxBlobSizeBytes, batch ? _maxBatchSizeBytes : null);
    }
}
