using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GitWrapper.Internal
{
    // File handles also coordinate separate worker processes on the same local volume.
    // Never unlink a lock file: a waiter could otherwise lock a different inode.
    internal sealed class RepositoryGate
    {
        private const int LockRetryDelayMilliseconds = 25;
        private const int HResultCodeMask = 0xffff;
        private const int WindowsSharingViolation = 32;
        private const int LinuxEagain = 11;
        private const int BsdEagain = 35;

        private readonly string _root;
        private readonly int _readers;

        internal RepositoryGate(string root, int maxConcurrentReads)
        {
            if (maxConcurrentReads <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxConcurrentReads), maxConcurrentReads, "The read limit must be positive.");
            }
            _readers = maxConcurrentReads;
            var key = Encoding.UTF8.GetBytes(RepositoryPaths.LockIdentity(root));
#if NET10_0_OR_GREATER
            var name = Convert.ToHexString(SHA256.HashData(key));
#else
            using var hash = SHA256.Create();
            var name = BitConverter.ToString(hash.ComputeHash(key)).Replace("-", "");
#endif
            _root = Path.Combine(Path.GetTempPath(), "GitWrapperLocks", name);
        }

        // Unknown commands and commands with both read and write forms default to exclusive.
        internal static bool IsRead(IReadOnlyList<string> args)
        {
            var i = args.Count > 0 && args[0] == "--literal-pathspecs" ? 1 : 0;
            if (args.Count <= i)
            {
                return false;
            }
            return args[i] switch
            {
                "diff" or "log" or "cat-file" or "ls-tree" or "ls-files" or "for-each-ref" or
                "rev-parse" or "rev-list" or "merge-base" or "blame" or "show" or "show-ref" or
                "ls-remote" or "archive" or "count-objects" or "status" or "describe" => true,
                "worktree" or "stash" => args.Count > i + 1 && args[i + 1] == "list",
                "remote" => args.Count == i + 2 && args[i + 1] == "-v",
                _ => false
            };
        }

        internal async Task<FileStream> EnterAsync(bool exclusive, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(_root);
            var admission = await WaitAsync("admission.lock", token).ConfigureAwait(false);
            try
            {
                if (exclusive)
                {
                    // No new readers can enter. Drain all outstanding slots before updating.
                    // Check even slots created by another worker with a higher limit.
                    foreach (var path in Directory.GetFiles(_root, "reader-*.lock"))
                    {
                        using var slot = await WaitAsync(Path.GetFileName(path), token).ConfigureAwait(false);
                    }
                    return admission;
                }

                var reader = await WaitForReaderAsync(token).ConfigureAwait(false);
                admission.Dispose();
                return reader;
            }
            catch
            {
                admission.Dispose();
                throw;
            }
        }

        private async Task<FileStream> WaitForReaderAsync(CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i < _readers; i++)
                {
                    var slot = TryOpen(Slot(i));
                    if (slot != null)
                    {
                        return slot;
                    }
                }
                await Task.Delay(LockRetryDelayMilliseconds, token).ConfigureAwait(false);
            }
        }

        private static string Slot(int i) => "reader-" + i.ToString(CultureInfo.InvariantCulture) + ".lock";

        private async Task<FileStream> WaitAsync(string name, CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var file = TryOpen(name);
                if (file != null)
                {
                    return file;
                }
                await Task.Delay(LockRetryDelayMilliseconds, token).ConfigureAwait(false);
            }
        }

        private FileStream? TryOpen(string name)
        {
            try
            {
                return new FileStream(Path.Combine(_root, name), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException ex) when ((ex.HResult & HResultCodeMask) is
                WindowsSharingViolation or LinuxEagain or BsdEagain)
            {
                return null;
            }
        }
    }
}
