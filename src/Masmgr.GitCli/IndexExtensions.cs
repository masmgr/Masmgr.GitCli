using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Operations;

namespace Masmgr.GitCli
{
    /// <summary>Convenience overloads for individual paths and path lists.</summary>
    public static class IndexExtensions
    {
        /// <summary>Removes one file from the index and optionally from the working directory.</summary>
        public static Task RemoveAsync(this IndexOperations index, string path, bool removeFromWorkingDirectory = true,
            bool force = false, CancellationToken cancellationToken = default)
        {
            Guard.NotNull(index, nameof(index));
            Guard.FilePath(path, nameof(path));
            return index.RemoveAsync(new[] { path }, removeFromWorkingDirectory, force, cancellationToken);
        }

        /// <summary>Removes one file synchronously.</summary>
        public static void Remove(this IndexOperations index, string path, bool removeFromWorkingDirectory = true, bool force = false) =>
            SyncRunner.Run(() => index.RemoveAsync(path, removeFromWorkingDirectory, force));

        /// <summary>Stages multiple literal paths. Use the collection overload for options or cancellation.</summary>
        public static Task StageAsync(this IGitRepository repo, params string[] paths) =>
            Guard.NotNull(repo, nameof(repo)).StageAsync(paths);

        /// <summary>Stages multiple literal paths.</summary>
        public static void Stage(this IGitRepository repo, params string[] paths) =>
            SyncRunner.Run(() => repo.StageAsync(paths));

        /// <summary>Unstages multiple literal paths. Use the collection overload for options or cancellation.</summary>
        public static Task UnstageAsync(this IGitRepository repo, params string[] paths) =>
            Guard.NotNull(repo, nameof(repo)).UnstageAsync(paths);

        /// <summary>Unstages multiple literal paths.</summary>
        public static void Unstage(this IGitRepository repo, params string[] paths) =>
            SyncRunner.Run(() => repo.UnstageAsync(paths));

        /// <summary>Stages multiple literal paths. Use the collection overload for options or cancellation.</summary>
        public static Task StageAsync(this IndexOperations index, params string[] paths) =>
            Guard.NotNull(index, nameof(index)).StageAsync(paths);

        /// <summary>Stages multiple literal paths.</summary>
        public static void Stage(this IndexOperations index, params string[] paths) =>
            SyncRunner.Run(() => index.StageAsync(paths));

        /// <summary>Unstages multiple literal paths. Use the collection overload for options or cancellation.</summary>
        public static Task UnstageAsync(this IndexOperations index, params string[] paths) =>
            Guard.NotNull(index, nameof(index)).UnstageAsync(paths);

        /// <summary>Unstages multiple literal paths.</summary>
        public static void Unstage(this IndexOperations index, params string[] paths) =>
            SyncRunner.Run(() => index.UnstageAsync(paths));

        /// <summary>Removes multiple literal paths. Use the collection overload for options or cancellation.</summary>
        public static Task RemoveAsync(this IndexOperations index, params string[] paths) =>
            Guard.NotNull(index, nameof(index)).RemoveAsync(paths);

        /// <summary>Removes multiple literal paths.</summary>
        public static void Remove(this IndexOperations index, params string[] paths) =>
            SyncRunner.Run(() => index.RemoveAsync(paths));
    }
}
