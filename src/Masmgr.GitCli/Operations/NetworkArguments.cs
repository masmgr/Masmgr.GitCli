using System;
using System.Collections.Generic;
using System.Globalization;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Options;

namespace Masmgr.GitCli.Operations
{
    internal static class NetworkArguments
    {
        internal static IReadOnlyList<string> Fetch(string? remoteName, FetchOptions options, bool allRemotes)
        {
            if (allRemotes && remoteName != null)
            {
                throw new ArgumentException("Pass remoteName: null when fetching all remotes.", nameof(remoteName));
            }
            if (remoteName == null && options.RefSpecs != null)
            {
                throw new ArgumentException("Fetch refspecs require a single explicit remote.", nameof(remoteName));
            }

            Guard.Positive(options.Depth, nameof(options.Depth));
            var args = new List<string> { "fetch" };

            if (options.Prune)
            {
                args.Add("--prune");
            }

            if (options.FetchTags)
            {
                args.Add("--tags");
            }

            if (options.Depth.HasValue)
            {
                args.Add("--depth=" + options.Depth.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (options.Progress != null)
            {
                args.Add("--progress");
            }

            if (allRemotes)
            {
                args.Add("--all");
            }
            else if (remoteName != null)
            {
                AppendRemote(args, remoteName);
                if (options.RefSpecs != null)
                {
                    if (options.RefSpecs.Count == 0)
                    {
                        throw new ArgumentException("Specify at least one refspec or omit the filter.", nameof(options));
                    }
                    foreach (var spec in options.RefSpecs)
                    {
                        args.Add(Guard.NotNullOrWhiteSpace(spec, nameof(options), "Fetch refspecs cannot be blank."));
                    }
                }
            }

            return args;
        }

        internal static MergeCommand Pull(string? remoteName, string? branchName, PullOptions options)
        {
            var (operation, args) = PullFlags(options);
            if (remoteName != null)
            {
                AppendRemote(args, remoteName);
                if (branchName != null)
                {
                    args.Add(Guard.NotNullOrWhiteSpace(branchName, nameof(branchName)));
                }
            }
            else if (branchName != null)
            {
                throw new ArgumentException("Specify a remote when pulling a branch.", nameof(remoteName));
            }

            return new MergeCommand(operation, args);
        }

        // Snapshot the flags before the asynchronous tracking lookup. Each target gets its own argument list.
        internal static Func<TrackingTarget, MergeCommand> PrepareTrackingPull(PullOptions options)
        {
            var (operation, flags) = PullFlags(options);
            return target => new MergeCommand(operation, WithRemote(flags, target.Remote, target.Destination));
        }

        private static (MergeOperation Operation, List<string> Args) PullFlags(PullOptions options)
        {
            if (options.Rebase && options.FastForwardStrategy == FastForwardStrategy.FastForwardOnly)
            {
                throw new ArgumentException("Fast-forward-only prevents rebasing a diverged branch.", nameof(options));
            }

            var args = new List<string> { "pull" };

            var operation = options.Rebase ? MergeOperation.PullWithRebase : MergeOperation.Pull;
            if (operation == MergeOperation.PullWithRebase)
            {
                args.Add("--rebase");
            }

            if (options.Prune)
            {
                args.Add("--prune");
            }

            MergeCommand.AppendFastForwardStrategy(args, options.FastForwardStrategy);
            return (operation, args);
        }

        internal static IReadOnlyList<string> Push(string remoteName, string? refSpec, PushOptions options)
        {
            var args = PushFlags(options, refSpec);
            AppendRemote(args, remoteName, refSpec);
            return args;
        }

        internal static Func<TrackingTarget, IReadOnlyList<string>> PrepareTrackingPush(PushOptions options)
        {
            var flags = PushFlags(options, refSpec: null);
            return target => WithRemote(flags, target.Remote, target.Local + ":" + target.Destination);
        }

        private static List<string> PushFlags(PushOptions options, string? refSpec)
        {
            ValidatePush(refSpec, options);
            var args = new List<string> { "push" };

            if (options.Force)
            {
                args.Add("--force");
            }
            else if (options.ForceWithLease)
            {
                args.Add("--force-with-lease");
            }

            if (options.SetUpstream)
            {
                args.Add("--set-upstream");
            }

            if (options.PushTags)
            {
                args.Add("--tags");
            }

            if (options.Delete)
            {
                args.Add("--delete");
            }

            if (options.Progress != null)
            {
                args.Add("--progress");
            }

            return args;
        }

        private static void ValidatePush(string? refSpec, PushOptions options)
        {
            if (options.Force && options.ForceWithLease)
            {
                throw new ArgumentException("Choose either Force or ForceWithLease.", nameof(options));
            }

            if (options.Delete)
            {
                Guard.NotNullOrWhiteSpace(refSpec, nameof(refSpec), "Deletion requires a target ref.");
                if (options.PushTags || options.SetUpstream || refSpec!.IndexOf(':') >= 0)
                {
                    throw new ArgumentException("Delete requires a single target without PushTags or SetUpstream.", nameof(options));
                }
            }
        }

        private static List<string> WithRemote(List<string> flags, string remoteName, string refSpec)
        {
            var args = new List<string>(flags);
            AppendRemote(args, remoteName, refSpec);
            return args;
        }

        private static void AppendRemote(List<string> args, string remoteName, string? refSpec = null)
        {
            args.Add("--");
            args.Add(Guard.NotNullOrWhiteSpace(remoteName, nameof(remoteName), "Remote name cannot be empty."));
            if (refSpec != null)
            {
                args.Add(Guard.NotNullOrWhiteSpace(refSpec, nameof(refSpec)));
            }
        }
    }
}
