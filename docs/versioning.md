# Versioning and compatibility policy

A first published package ID, release version and public repository URL are pending.
Local package versions are for testing. A successful pack does not publish a release.

## Changes consumers can expect

- Patch releases fix defects without intentional breaking changes.
- Minor releases add compatible capabilities. Prefer a new overload or a focused interface over adding required members to an existing interface.
- After 1.0, breaking changes require a major version. During 0.x, put incompatible changes in a new minor version. Mark previews with a prerelease suffix.
- Treat removals, changed signatures, stricter validation, changed defaults or exception behavior, higher Git requirements and dropped target frameworks as potential breaks.
- Document the previous behavior, replacement and migration steps before release. Where practical, mark a replacement with an obsolete warning on the old API for at least one minor release before removal.

## Release review

1. Review the public surface in `src/Masmgr.GitCli/PublicAPI.Unshipped.txt` and behavioral differences in the [compatibility guide](compatibility.md). Include callers using both synchronous and asynchronous APIs.
2. Run formatting, the Release build, both test frameworks and the [migration checks](libgit2sharp-migration.md). Record the SDK and Git versions used.
3. For a published release, move released entries into `PublicAPI.Shipped.txt` and keep pending entries separate. Confirm authorship, MIT license, approved package ID, version, project URL and repository URL.
4. Pack locally and inspect the manifest, standalone README, icon, license, XML docs, target assemblies and symbols. Restore the package in a clean consumer before distribution.

## Building, Testing, and Coverage

The build loads [CodeMetricsConfig.txt](../CodeMetricsConfig.txt) for all projects.
It limits cyclomatic complexity to 15 and class coupling to 40, and requires a
maintainability index of at least 20. The public `GitRepository` facade has a
type-specific CA1506 exception to preserve its existing API across operation groups.

```powershell
# Build (enforces analyzers, code style, complexity metrics, and XML documentation)
dotnet build Masmgr.GitCli.sln -c Release

# Run unit, FsCheck property-based, Git CLI integration and compatibility tests
dotnet test Masmgr.GitCli.sln -c Release

# Compare both libraries on the same temporary repositories
dotnet test tests/Masmgr.GitCli.CompatibilityTests/Masmgr.GitCli.CompatibilityTests.csproj -c Release

# Collect Cobertura code coverage
dotnet test Masmgr.GitCli.sln --collect:"XPlat Code Coverage" --settings coverlet.runsettings --results-directory TestResults
```

The [repository suite](../tests/Masmgr.GitCli.CompatibilityTests/RepositoryCompatibilityTests.cs)
compares Masmgr.GitCli with LibGit2Sharp 0.30.0 on .NET 10 and .NET Framework 4.8.
It covers repository discovery, snapshot metadata, single-file and aggregate status,
pathspec staging, upstream tracking, push and pull, renames, diffs, commit messages,
signatures, annotated tags, detached HEAD, binary content and conflicts.
The Masmgr.GitCli library and its NuGet package have no dependency on LibGit2Sharp.
