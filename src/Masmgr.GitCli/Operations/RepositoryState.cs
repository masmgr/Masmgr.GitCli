using Masmgr.GitCli.Internal;

namespace Masmgr.GitCli.Operations
{
    // A discovery context and an opened repository can have different roots and locks.
    internal sealed class RepositoryState
    {
        internal string WorkingDirectory { get; }
        internal RepositoryLocation? Location { get; }
        internal RepositorySettings Settings { get; }
        internal RepositoryGate Gate { get; }

        internal RepositoryState(string workingDirectory, RepositorySettings settings, RepositoryLocation? location)
        {
            WorkingDirectory = Guard.NotNull(workingDirectory, nameof(workingDirectory));
            Location = location;
            Settings = settings;
            Gate = new RepositoryGate(RepositoryPaths.LockIdentity(workingDirectory, location?.GitDirectory),
                settings.MaxConcurrentReads);
        }
    }
}
