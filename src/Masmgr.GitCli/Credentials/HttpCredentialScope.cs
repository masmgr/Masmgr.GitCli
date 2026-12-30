using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;

namespace Masmgr.GitCli.Credentials
{
    internal static class HttpCredentialScope
    {
        // Git appends get/store/erase. Read Git's structured fields instead of parsing
        // localized prompts or matching a host name somewhere in the URL path.
        internal const string Helper =
            "credential.helper=!f() { [ \"$1\" = get ] || return 0; " +
            "protocol= host=; while IFS= read -r line && [ -n \"$line\" ]; do " +
            "case $line in protocol=*) protocol=${line#*=};; host=*) host=${line#*=};; esac; done; " +
            "host=$(printf '%s' \"$host\" | LC_ALL=C tr 'A-Z' 'a-z') || return 1; " +
            "case \"$protocol:$host\" in https:*:443|http:*:80) host=${host%:*};; esac; " +
            "[ \"$protocol://$host\" = \"$MASMGR_HTTP_ORIGIN\" ] || return 0; " +
            "printf 'username=%s\\npassword=%s\\n' \"$MASMGR_HTTP_USER\" \"$MASMGR_HTTP_PASSWORD\"; }; f";

        internal static async Task<string?> ResolveAsync(CliWrapGitCommandExecutor executor,
            GitCommandRequest request, CancellationToken token)
        {
            var args = request.Arguments;
            if (request.Credentials is not UsernamePasswordCredentials || args.Count == 0)
            {
                return null;
            }

            var target = request.Target ?? StandaloneTarget(args);
            if (!target.HasValue)
            {
                return null;
            }
            var remote = target.Value.Remote;
            if (remote != null && Uri.TryCreate(remote, UriKind.Absolute, out var uri))
            {
                return Origin(uri);
            }

            if (args[0] == "clone")
            {
                return null;
            }

            // Resolve named remotes (including pushurl) or the current branch's default
            // without contacting the server or passing credentials to the lookup.
            var lookup = args[0] == "push" && remote != null
                ? new[] { "remote", "get-url", "--push", "--", remote }
                : remote == null ? new[] { "ls-remote", "--get-url" }
                : new[] { "ls-remote", "--get-url", "--", remote };
            // The outer invocation already owns the deadline. Disable a second executor timer.
            var result = await executor.ExecuteAsync(new GitCommandRequest(lookup, request.WorkingDirectory,
                environmentVariables: request.EnvironmentVariables, throwOnNonZeroExitCode: false,
                timeout: TimeSpan.Zero), token).ConfigureAwait(false);
            return result.IsSuccess && Uri.TryCreate(result.StandardOutput.TrimEnd('\r', '\n'), UriKind.Absolute, out uri)
                ? Origin(uri) : null;
        }

        // Direct executor callers do not have the facade's target metadata. Accept only
        // unambiguous forms. An unknown option might consume the following operand.
        private static CredentialTarget? StandaloneTarget(IReadOnlyList<string> args)
        {
            var command = args[0];
            if (command == "submodule")
            {
                return args.Count > 1 && args[1] == "update" ? new CredentialTarget(null) : null;
            }
            if (command is not ("clone" or "fetch" or "pull" or "push" or "ls-remote"))
            {
                return null;
            }

            for (int i = 1; i < args.Count; i++)
            {
                var arg = args[i];
                if (arg == "--")
                {
                    return i + 1 < args.Count ? new CredentialTarget(args[i + 1]) : null;
                }
                if (!arg.StartsWith("-", StringComparison.Ordinal))
                {
                    return new CredentialTarget(arg);
                }
                if (arg is "--depth" or "--filter" or "--branch" or "-b" or "--origin" or "-o" or "--upload-pack")
                {
                    if (++i == args.Count)
                    {
                        return null;
                    }
                }
                else if (!IsFlag(arg))
                {
                    return null;
                }
            }

            return command is "fetch" or "pull" or "ls-remote" ? new CredentialTarget(null) : null;
        }

        private static bool IsFlag(string arg) =>
            arg.StartsWith("--filter=", StringComparison.Ordinal) ||
            arg.StartsWith("--depth=", StringComparison.Ordinal) || arg.StartsWith("--branch=", StringComparison.Ordinal) ||
            arg.StartsWith("--origin=", StringComparison.Ordinal) || arg.StartsWith("--upload-pack=", StringComparison.Ordinal) ||
            arg is "--recurse-submodules" or "--recursive" or "--single-branch" or "--bare" or "--mirror"
                or "--quiet" or "-q" or "--verbose" or "-v" or "--progress" or "--prune" or "--all" or "--tags"
                or "--no-checkout" or "--no-tags" or "--symref" or "--atomic"
                or "--heads" or "--refs" or "--exit-code" or "--force" or "--force-with-lease" or "--set-upstream"
                or "--rebase" or "--no-rebase" or "--ff-only" or "--no-ff" or "--delete";

        private static string? Origin(Uri uri) =>
            uri.Scheme is "http" or "https" ? uri.Scheme + "://" + uri.Authority : null;
    }
}
