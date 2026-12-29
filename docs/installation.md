# Installation and environment checks

## Requirements

- **Git CLI**: Git **2.23+** available on `PATH` (or explicitly configured via `GitRepositoryOptions.GitExecutablePath`).
  - `Maintenance.WriteCommitGraphAsync()` (`--changed-paths`) requires **Git 2.27+**.
  - `InitOptions.InitialBranchName` (`--initial-branch`) requires **Git 2.28+**. Omit this option on older versions.
  - `RepackOptions.Geometric` (`--geometric=2`) requires **Git 2.31+**.
- **Runtime**: `.NET 10+` (LTS) or `.NET Framework 4.8+` (via `netstandard2.0`).

## Installation

Install the [Git CLI](https://git-scm.com/downloads) on each machine that runs the application.
On Windows, install Git for Windows and restart the terminal or application so it picks up the new `PATH`.
Run `git --version` under the account that will run your app. The library does not bundle Git.

### Install from NuGet.org

Run the following command in the directory containing your application's project file.

```powershell
dotnet add package Masmgr.GitCli
```

In Visual Studio, open **Manage NuGet Packages** for the project, select
**nuget.org** as the source and install [Masmgr.GitCli](https://www.nuget.org/packages/Masmgr.GitCli).
NuGet selects the `netstandard2.0` assembly for .NET Framework 4.8.

### Build from source

For a source build, run the commands below from the repository root with the .NET SDK. Replace
`../MyApp/MyApp.csproj` with your application's project file. Choose one installation method.

**Project reference** works directly from this checkout.

```powershell
dotnet add ../MyApp/MyApp.csproj reference ./src/Masmgr.GitCli/Masmgr.GitCli.csproj
```

**Local NuGet package** lets another project consume a build from this checkout.
Keep your normal NuGet sources enabled for dependencies. Use a fresh version for
each local build to avoid reusing a cached package.

```powershell
dotnet pack ./src/Masmgr.GitCli/Masmgr.GitCli.csproj -c Release -p:PackageVersion=0.0.0-local.1 -o ./src/Masmgr.GitCli/bin/local-feed
dotnet add ../MyApp/MyApp.csproj package Masmgr.GitCli --version 0.0.0-local.1 --no-restore
dotnet restore ../MyApp/MyApp.csproj -p:RestoreAdditionalProjectSources="$((Resolve-Path ./src/Masmgr.GitCli/bin/local-feed).Path)"
```

For repeatable builds, add the local feed to your solution's NuGet sources.
In Visual Studio, select the local feed in Manage NuGet Packages, enable prerelease
versions and install the version you packed.

### .NET Framework compatibility

The examples use modern C# syntax. You can use the synchronous methods inside
existing .NET Framework applications.

The `netstandard2.0` build pins CliWrap to 3.10.1. This version uses
`Task.WhenAll` for pipe completion and registers the exit handler before
starting Git. Later builds tested on .NET Framework can lose a completion
notification under parallel load. Avoid overriding the package version in
the consuming application. The `net10.0` build uses CliWrap 3.12.0.

### Check Git before opening a repository

```csharp
using System;
using Masmgr.GitCli;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Exceptions;

var options = new GitRepositoryOptions
{
    // Uncomment to use an explicit executable instead of PATH.
    // GitExecutablePath = @"C:\Program Files\Git\cmd\git.exe",
    DefaultTimeout = TimeSpan.FromSeconds(10)
};

try
{
    var git = await GitEnvironment.GetInfoAsync(options);
    Console.WriteLine($"{git.ExecutablePath} ({git.Version})");
    if (!git.IsSupported)
    {
        Console.Error.WriteLine($"Install Git {GitEnvironment.MinimumSupportedVersion} or later.");
        return;
    }
}
catch (Exception ex) when (ex is GitException || ex is FormatException || ex is TimeoutException)
{
    Console.Error.WriteLine(ex.Message);
    return;
}
```

Pass the same options to `GitRepository.OpenFromAsync(path, options)` or
`new GitRepository(path, options)` to use the installation you checked.
An explicit executable path takes precedence. Otherwise the resolver checks `PATH`
and then the standard Git for Windows installation under Program Files.

| Question | API and behavior |
| --- | --- |
| Can Git report a version? | `GitEnvironment.IsAvailable()` returns false for a missing or failed executable, unrecognized output or timeout. An older Git can still be available. |
| Can I use the core operations? | `GitEnvironment.GetInfo().IsSupported` checks the minimum version. See [Requirements](#requirements) for feature-specific minimums. |
| Which Git was selected? | `GetInfo().ExecutablePath` is the absolute path. A custom executor can report a version without exposing a path, in which case the path is null. |
| Why did the probe fail? | `GetInfo()` throws `GitNotFoundException` for a missing executable or startup failure. Check the configured path and permissions. Other command errors, timeouts and invalid output also propagate. |

Each call runs one version probe. Call `GetInfoAsync` directly if you need details.
Both async methods propagate caller cancellation.

### Runnable samples

| Sample | What it does |
| --- | --- |
| [RepositoryInspector](../samples/RepositoryInspector/Program.cs) | Checks Git without a repository. With a path, shows the branch, five recent commits and status. Handles bare repositories and initial branches with no commits. |
| [ReleaseReport](../samples/ReleaseReport/Program.cs) | Compares two commits, branches or tags, reports per-file line counts and lists up to 20 commit summaries. |

```powershell
dotnet run --project samples/RepositoryInspector -f net10.0
dotnet run --project samples/RepositoryInspector -f net10.0 -- .
dotnet run --project samples/ReleaseReport -f net10.0 -- . HEAD~1 HEAD
```

Use a repository with at least two commits for the last command. Replace `.` with a file
or directory inside another repository. The inspector also accepts an executable path
after the repository path. Both samples support `-f net48` on Windows and leave files,
the staging area and history unchanged. Exit codes are 0 for success, 1 for an operation
failure and 2 for an incorrect number of arguments.

For a working example of a remote query, see [RemoteInspector](authentication.md).
For common errors see [troubleshooting](troubleshooting.md).
