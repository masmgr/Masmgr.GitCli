# Masmgr.GitCli

[![CI](https://github.com/masmgr/Masmgr.GitCli/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/masmgr/Masmgr.GitCli/actions/workflows/ci.yml)
[![NuGet version](https://img.shields.io/nuget/v/Masmgr.GitCli.svg)](https://www.nuget.org/packages/Masmgr.GitCli)
[![NuGet downloads](https://img.shields.io/nuget/dt/Masmgr.GitCli.svg)](https://www.nuget.org/packages/Masmgr.GitCli)
[![MIT License](https://img.shields.io/github/license/masmgr/Masmgr.GitCli.svg)](LICENSE)

Masmgr.GitCli lets C# applications use the installed Git CLI through synchronous and
asynchronous APIs. It targets .NET 10 and .NET Standard 2.0, with tests on .NET 10
and .NET Framework 4.8. It uses [CliWrap](https://github.com/Tyrrrz/CliWrap)
and has no runtime dependency on LibGit2Sharp.

- Inspect branches, history, status and diffs, including linked worktrees.
- Stage selected paths, commit, merge, fetch, pull and push.
- Stream history and binary content or read multiple blobs in one Git process.
- Pass cancellation tokens, configure timeouts and trace command durations.

## Installation

Install [Git](https://git-scm.com/downloads) **2.23 or later** on the application
host. Verify `git --version` under the application account. To install
[Masmgr.GitCli from NuGet.org](https://www.nuget.org/packages/Masmgr.GitCli),
run the following command in your application project directory.

```powershell
dotnet add package Masmgr.GitCli
```

See the [installation guide](docs/installation.md) for project references, local
packages, explicit Git paths and features that require newer Git versions.

## Quick start

This example accepts a directory inside a repository and reads the current state
without editing files. Each refresh starts fresh Git commands.

```csharp
using System;
using Masmgr.GitCli;
using Masmgr.GitCli.Options;

var repo = await GitRepository.TryOpenFromAsync(Environment.CurrentDirectory);
if (repo == null)
{
    Console.WriteLine("No repository found.");
    return;
}

var view = await repo.GetSnapshotAsync(new StatusOptions { IncludeIgnored = false });
Console.WriteLine(view.Head?.FriendlyName);
if (view.Status != null)
{
    foreach (var entry in view.Status)
    {
        Console.WriteLine($"{entry.State} {entry.FilePath}");
    }
}
```

Try the [repository inspector](samples/RepositoryInspector/Program.cs) from this checkout.

```powershell
dotnet run --project samples/RepositoryInspector -f net10.0 -- .
```

## Migrating from LibGit2Sharp

Masmgr.GitCli uses Git processes and explicit queries. Plan for process startup costs
and the Git configuration of the application account.

| LibGit2Sharp | Masmgr.GitCli |
| --- | --- |
| `new Repository(root)` | `new GitRepository(root)` for an exact root, or `GitRepository.OpenFrom(path)` to search parents |
| `repo.Head.Tip` | `repo.GetHeadCommit()` returns null before the first commit |
| `repo.RetrieveStatus(path)` | `repo.GetFileStatus(path)` for a literal path |
| `Commands.Stage(repo, "*.cs")` | `repo.StageByPathSpec("*.cs")` for patterns, `repo.Stage(path)` for literal paths |
| `repo.Commits.Take(10)` | `repo.Commits.GetRecent(10)` limits the query in Git |
| `repo.Network.Push(repo.Head)` | `repo.Network.PushCurrentBranch()` uses the configured upstream |

Read the [migration guide](docs/libgit2sharp-migration.md) for paired examples and
the [compatibility matrix](docs/compatibility.md) for tested behavior, API mapping
and differences such as commit ordering for tied timestamps.

## Guides and samples

| Goal | Start here |
| --- | --- |
| Work with files, branches and history | [Quick start](docs/quick-start.md) |
| Inspect a remote, authenticate or publish a branch | [Authentication](docs/authentication.md) · [RemoteInspector](samples/RemoteInspector/Program.cs) |
| Compare releases, batch reads and measure costs | [Performance](docs/performance.md) · [ReleaseReport](samples/ReleaseReport/Program.cs) |
| Coordinate concurrent reads and writes | [Repository concurrency](docs/performance.md#repository-concurrency) |
| Trace a command through the library or add an operation | [Architecture](docs/architecture.md) |
| Diagnose Git errors and deployment issues | [Troubleshooting](docs/troubleshooting.md) |
| Build, test and review breaking changes | [Versioning and release policy](docs/versioning.md) |

## Project scope

I maintain Masmgr.GitCli as a personal project. Feedback and contributions are
welcome. I prioritize changes based on my own needs.

## License

[MIT](LICENSE) © 2026 Masaki Ikeda
