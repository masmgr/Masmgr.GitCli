# Versioning and compatibility policy

The first NuGet release of `Masmgr.GitCli` will use version `0.1.0`.
The [library project](../src/Masmgr.GitCli/Masmgr.GitCli.csproj) defines the package
ID, version prefix and [repository URL](https://github.com/masmgr/Masmgr.GitCli).
Use a [local version](installation.md#installation) for development builds.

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

### Prepare the NuGet artifacts

From a clean checkout of the release commit, run the following commands with the
.NET SDK and Git available. Keep `ContinuousIntegrationBuild` enabled during the
build so the symbols reference the release commit through Source Link.

```powershell
dotnet build Masmgr.GitCli.sln -c Release -p:ContinuousIntegrationBuild=true
dotnet pack src/Masmgr.GitCli/Masmgr.GitCli.csproj -c Release --no-build -p:ContinuousIntegrationBuild=true -o artifacts/nuget
```

The Windows CI job also saves both files as `nuget-packages` on `main`.
Wait for all jobs to pass and match the repository commit in the package manifest
to the reviewed commit. Test the [package example](package/README.md#quick-start)
on .NET 10 and .NET Framework 4.8 using the local feed and an empty package cache.

Publication is manual. Confirm the owner, package ID and version on
[NuGet.org](https://www.nuget.org/packages/manage/upload) before submitting the
`.nupkg`. Publish its matching `.snupkg` for debugging. Neither CI nor the
commands above publish packages. After the first publication, update the
installation instructions to indicate availability.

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
