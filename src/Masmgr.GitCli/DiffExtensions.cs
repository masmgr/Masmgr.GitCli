using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Operations;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli
{
    /// <summary>Diff operations accepting commit objects and IDs.</summary>
    public static class DiffExtensions
    {
        /// <summary>Compares commits with line statistics. Omit the second commit to compare against local changes.</summary>
        public static Task<PatchStats> CompareAsync(this DiffOperations diff, ICommitReference from, ICommitReference? to = null, DiffOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(diff, nameof(diff)).CompareAsync(Guard.NotNull(from, nameof(from)).Sha, to?.Sha, options, cancellationToken);

        /// <summary>Compares commits with line statistics. Omit the second commit to compare against local changes.</summary>
        public static PatchStats Compare(this DiffOperations diff, ICommitReference from, ICommitReference? to = null, DiffOptions? options = null) =>
            SyncRunner.Run(() => diff.CompareAsync(from, to, options));

        /// <summary>Compares commits with raw object IDs. Omit the second commit to compare against local changes.</summary>
        public static Task<IReadOnlyList<DiffEntry>> CompareRawAsync(this DiffOperations diff, ICommitReference from, ICommitReference? to = null, DiffOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(diff, nameof(diff)).CompareRawAsync(Guard.NotNull(from, nameof(from)).Sha, to?.Sha, options, cancellationToken);

        /// <summary>Compares commits with raw object IDs. Omit the second commit to compare against local changes.</summary>
        public static IReadOnlyList<DiffEntry> CompareRaw(this DiffOperations diff, ICommitReference from, ICommitReference? to = null, DiffOptions? options = null) =>
            SyncRunner.Run(() => diff.CompareRawAsync(from, to, options));

        /// <summary>Compares commits by path. Omit the second commit to compare against local changes.</summary>
        public static Task<IReadOnlyList<string>> CompareFileNamesAsync(this DiffOperations diff, ICommitReference from, ICommitReference? to = null, DiffOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(diff, nameof(diff)).CompareFileNamesAsync(Guard.NotNull(from, nameof(from)).Sha, to?.Sha, options, cancellationToken);

        /// <summary>Compares commits by path. Omit the second commit to compare against local changes.</summary>
        public static IReadOnlyList<string> CompareFileNames(this DiffOperations diff, ICommitReference from, ICommitReference? to = null, DiffOptions? options = null) =>
            SyncRunner.Run(() => diff.CompareFileNamesAsync(from, to, options));

        /// <summary>Compares commits by change type. Omit the second commit to compare against local changes.</summary>
        public static Task<IReadOnlyList<DiffEntry>> CompareFileChangesAsync(this DiffOperations diff, ICommitReference from, ICommitReference? to = null, DiffOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(diff, nameof(diff)).CompareFileChangesAsync(Guard.NotNull(from, nameof(from)).Sha, to?.Sha, options, cancellationToken);

        /// <summary>Compares commits by change type. Omit the second commit to compare against local changes.</summary>
        public static IReadOnlyList<DiffEntry> CompareFileChanges(this DiffOperations diff, ICommitReference from, ICommitReference? to = null, DiffOptions? options = null) =>
            SyncRunner.Run(() => diff.CompareFileChangesAsync(from, to, options));

        /// <summary>Compares commits as a patch. Omit the second commit to compare against local changes.</summary>
        public static Task<string> ComparePatchAsync(this DiffOperations diff, ICommitReference from, ICommitReference? to = null, DiffOptions? options = null, CancellationToken cancellationToken = default) =>
            Guard.NotNull(diff, nameof(diff)).ComparePatchAsync(Guard.NotNull(from, nameof(from)).Sha, to?.Sha, options, cancellationToken);

        /// <summary>Compares commits as a patch. Omit the second commit to compare against local changes.</summary>
        public static string ComparePatch(this DiffOperations diff, ICommitReference from, ICommitReference? to = null, DiffOptions? options = null) =>
            SyncRunner.Run(() => diff.ComparePatchAsync(from, to, options));
    }
}
