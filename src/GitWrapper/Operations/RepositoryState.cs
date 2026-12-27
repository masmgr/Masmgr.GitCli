using System;
using GitWrapper.Credentials;
using GitWrapper.Execution;
using GitWrapper.Internal;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    // Capture options once. Nested operations share the gate and configuration, never a read budget.
    internal sealed class RepositoryState
    {
        private readonly long? _maxBlobSizeBytes;
        private readonly long? _maxBatchSizeBytes;

        internal string WorkingDirectory { get; }
        internal RepositoryLocation? Location { get; }
        internal IGitCommandExecutor Executor { get; }
        internal GitCredentials? DefaultCredentials { get; }
        internal RepositoryGate Gate { get; }

        internal RepositoryState(string workingDirectory, GitRepositoryOptions? options, RepositoryLocation? location)
        {
            WorkingDirectory = Guard.NotNull(workingDirectory, nameof(workingDirectory));
            Location = location;
            Executor = GitExecutorFactory.Create(options);
            DefaultCredentials = options?.DefaultCredentials;

            var maxBlobSizeBytes = options?.MaxBlobSizeBytes;
            var maxBatchSizeBytes = options?.MaxBatchSizeBytes;
            _maxBlobSizeBytes = ValidateLimit(maxBlobSizeBytes, nameof(maxBlobSizeBytes));
            _maxBatchSizeBytes = ValidateLimit(maxBatchSizeBytes, nameof(maxBatchSizeBytes));

            Gate = new RepositoryGate(RepositoryPaths.LockIdentity(workingDirectory, location?.GitDirectory),
                options?.MaxConcurrentReads ?? GitRepositoryOptions.DefaultMaxConcurrentReads);
        }

        private static long? ValidateLimit(long? value, string paramName) =>
            value < 0 ? throw new ArgumentOutOfRangeException(paramName) : value;

        internal BlobReadBudget CreateReadBudget(bool batch) =>
            new BlobReadBudget(_maxBlobSizeBytes, batch ? _maxBatchSizeBytes : null);
    }
}
