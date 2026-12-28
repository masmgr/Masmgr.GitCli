# Masmgr.GitCli

Use the installed Git CLI from .NET 10 or .NET Framework 4.8 (via .NET Standard 2.0).
The library uses CliWrap. It does not bundle Git or require LibGit2Sharp.

Install [Git](https://git-scm.com/downloads) 2.23 or newer on the application host.
Run `git --version` as the application user or set `GitRepositoryOptions.GitExecutablePath`.
Initial branch selection requires Git 2.28, changed-path commit graphs require 2.27
and geometric repacks require 2.31.

## Quick start

```powershell
dotnet add package Masmgr.GitCli
```

Run the following code inside a Git worktree.

```csharp
using System;
using Masmgr.GitCli;

class Program
{
    static void Main()
    {
        if (GitRepository.TryOpenFrom(Environment.CurrentDirectory, out var repo))
        {
            var view = repo.GetSnapshot();
            Console.WriteLine(view.Head?.FriendlyName);
            Console.WriteLine(view.Status?.IsDirty);
        }
    }
}
```

For .NET Framework 4.8, keep the pinned CliWrap 3.10.1 dependency to avoid
hangs under parallel load. See the [installation guide](https://github.com/masmgr/Masmgr.GitCli/blob/main/docs/installation.md)
and [samples](https://github.com/masmgr/Masmgr.GitCli/tree/main/samples).

## Migrating from LibGit2Sharp

- Use `new GitRepository(root)` for an exact root. `TryOpenFromAsync(path)` searches parents and returns null on absence. Git errors propagate.
- Use `repo.GetFileStatus(path)` for a literal path and `repo.RetrieveStatus()` for a worktree. Bare repositories have no worktree.
- Use `repo.Stage(path)` for a literal file or `repo.StageByPathSpec("*.cs")` for a pattern.
- Use `repo.Commits.GetRecent(10)` to limit history at the source. Equal timestamps may produce different ordering across Git implementations.
- Use `repo.Network.PullCurrentBranch()` and `PushCurrentBranch()` for tracked branches. Check merge results for conflicts.
- Supply credentials through operation options or a configured Git helper. Keep secrets out of remote URLs.

Async methods accept cancellation tokens. To diagnose a failure, check
`GitEnvironment.GetInfo()`, the working directory and the exception type.
For repeated reads use a snapshot or `repo.Objects.ReadFilesBatchAsync`.

## Project scope

I maintain Masmgr.GitCli as a personal project. Feedback and contributions are
welcome. I prioritize changes based on my own needs.

MIT License. Copyright (c) 2026 Masaki Ikeda. The package includes the license text.
