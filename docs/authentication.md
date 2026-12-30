# Authentication and remote operations

## Inspect a remote before fetching

[RemoteInspector](../samples/RemoteInspector/Program.cs) reads advertised references
with `git ls-remote`. It does not fetch objects, update tracking branches or push.
Use a trusted checkout and verify the configured remote URL and any Git URL rewrites
before supplying credentials. Pass a configured name such as `origin`.

```powershell
dotnet run --project samples/RemoteInspector -f net10.0 -- . origin
dotnet run --project samples/RemoteInspector -f net10.0 -- . origin https
dotnet run --project samples/RemoteInspector -f net10.0 -- . origin ssh
```

Choose the command matching your remote. On Windows you can use `-f net48`.

| Mode | Inputs |
| --- | --- |
| `default` (omitted) | Use Git configuration, a credential helper or SSH agent. Also works with a local repository as the remote. |
| `https` | Use an HTTPS URL without user information. Supply `MASMGR_GITCLI_USER` and `MASMGR_GITCLI_TOKEN` in the sample process environment via a secret store. |
| `ssh` | Use an `ssh://` URL and set `MASMGR_GITCLI_SSH_KEY` to the absolute path of a private key. Verify the host key and provision known_hosts first. For scp-style URLs use default mode with an SSH agent. |

The sample sets a 30-second per-command timeout. Ctrl+C requests cancellation.
Exit codes are 0 for success, 1 for an operation failure, 2 for invalid input and
130 for cancellation. Git terminal prompts are disabled. With explicit credentials the executor resets
configured credential helpers for the command. Username/password credentials are
returned only for the target HTTP(S) scheme, host and port. Host names are
case-insensitive. An omitted port matches the scheme's default (80 for HTTP
and 443 for HTTPS). Named remotes use
the configured URL (push URL for pushes). Submodule updates and multi-remote
fetches use the default remote as their credential scope. Use separate calls
for different origins. Unresolved origins receive no credentials.

Repository operations pass the intended remote directly to the executor.
Standalone `GitCommandRequest` calls support a positional remote with or without
`--` for clone, fetch, pull, push and ls-remote. For example, both
`["fetch", "team"]` and `["fetch", "--", "team"]` select `team`. If an option
makes the target ambiguous, the executor withholds the credentials. Specify
the push remote explicitly because Git may select a different push destination.

For commands with additional options, call `WithCredentialTarget` on the request
and execute the returned copy. This selects the trusted remote or URL for HTTP
authentication without changing the arguments or the original request. A named
remote uses its push URL for `push`. The helper still checks each credential
challenge against the selected origin.

```csharp
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Execution;

var request = new GitCommandRequest(
    new[] { "ls-remote", "--sort=refname", "--", "team" },
    workingDirectory: repositoryPath,
    credentials: new UsernamePasswordCredentials("alice", personalAccessToken))
    .WithCredentialTarget("team");

var result = await new CliWrapGitCommandExecutor().ExecuteAsync(request);
```

The executor masks complete `http.extraHeader` values in command traces and
classified errors, including multiline headers and NUL-delimited configuration
records. Successful command output may contain credentials. Avoid logging it.

The helper reads secrets from the child process environment. Only run trusted
local hooks, filters and remote helpers. The standalone GitAskPassScope API
does not restrict hosts and should only be used for trusted single-origin commands.
Pass its environment to Git. Git invokes the UTF-8 shell script through its
shebang, including on Git for Windows. Applications that previously launched
`ScriptPath` as a Windows batch file should use Git to invoke it instead.
On Unix the script uses owner-only permissions. Permission failures stop
creation and trigger cleanup.

## Use credentials in an application

Read `personalAccessToken` from your secret store. Keep secrets out of URLs,
command arguments, source files and logs. Use per-call credentials when different
remotes use different identities. `GitRepositoryOptions.DefaultCredentials`
applies to operations without explicit credentials.

```csharp
using Masmgr.GitCli;
using Masmgr.GitCli.Credentials;
using Masmgr.GitCli.Options;

// HTTPS (PAT / username & password) via a command-scoped credential helper
var httpsCreds = new UsernamePasswordCredentials("x-access-token", personalAccessToken);
await GitRepository.CloneAsync(
    "https://github.com/org/repo.git",
    @"C:\work\repo",
    new CloneOptions { Credentials = httpsCreds });

// SSH private key via GIT_SSH_COMMAND
var sshCreds = new SshKeyCredentials(@"C:\Users\alice\.ssh\id_ed25519");
await repo.Network.FetchAsync("origin", new FetchOptions { Credentials = sshCreds });
```

## Selecting a remote and branch

For a branch with a configured upstream, use `repo.Network.PullCurrentBranch()`
and `repo.Network.PushCurrentBranch()`. Both use the tracked remote and branch,
even if the local name differs. `repo.Network.Push(branch)` uses the supplied local
branch's upstream. A missing upstream, detached HEAD or unborn current branch causes
the current-branch shortcuts to throw `InvalidOperationException` before transfer.

```csharp
// First publication to a same-named branch on origin, with tracking.
await repo.Network.PushCurrentBranchAsync("origin", new PushOptions { SetUpstream = true });

// Subsequent updates use the configured upstream.
await repo.Network.PullCurrentBranchAsync();
await repo.Network.PushCurrentBranchAsync();
await repo.Network.FetchAllAsync(new FetchOptions { Prune = true });
```

An explicit push remote always selects the same branch name as the local branch.
Use `Push(remoteName, refSpec)` for a different destination or a deletion.

```csharp
// Choose one pull mode.
await repo.Network.PullAsync();                  // configured upstream
// await repo.Network.PullAsync("origin", "topic"); // explicit source

// Fetch defaults to origin. Pass null explicitly for all remotes.
await repo.Network.FetchAsync(null, new FetchOptions { AllRemotes = true });
```

Masmgr.GitCli checks these combinations before starting Git and throws an
`ArgumentException` or a more specific argument exception for invalid input.

- **Pull** requires a remote when a branch is supplied. Replace `Pull(branchName: "topic")`
  with `Pull("origin", "topic")` after confirming the intended remote. Pull defaults to merge (`--no-rebase`), even if Git
  is configured to rebase. Set `Rebase = true` to rebase. This conflicts with
  fast-forward-only integration.
- **Fetch** requires a positive depth if supplied. Explicit refspecs require one remote.
  Do not combine `AllRemotes` with a remote name or refspecs.
- **Push** accepts either `Force` or `ForceWithLease`. With `Delete`, supply a single
  destination ref without a source, `PushTags` or `SetUpstream`.

A rejected push can mean the remote advanced. Fetch, review the divergence and
integrate changes before retrying. Inspect [merge results](compatibility.md#handling-merge-results)
before pushing after a pull.
