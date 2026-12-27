using System;
using System.Collections.Generic;
using System.Globalization;
using GitWrapper.Internal;
using GitWrapper.Options;

namespace GitWrapper.Operations
{
    internal static class NetworkArguments
    {
        internal static List<string> Fetch(string? remoteName, FetchOptions options, bool allRemotes)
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

        internal static (MergeOperation Operation, List<string> Args) Pull(
            PullOptions options, string? remoteName = null, string? branchName = null)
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

            return (operation, args);
        }

        internal static List<string> PushFlags(PushOptions options, string? refSpec)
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

        internal static void AppendRemote(List<string> args, string remoteName, string? refSpec = null)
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
