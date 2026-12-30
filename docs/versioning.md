# Versioning and compatibility policy

[Masmgr.GitCli 0.1.0](https://www.nuget.org/packages/Masmgr.GitCli/0.1.0) was the first NuGet release.
The [library project](../src/Masmgr.GitCli/Masmgr.GitCli.csproj) defines the package
ID, version prefix and [repository URL](https://github.com/masmgr/Masmgr.GitCli).
Use a [local version](installation.md#build-from-source) for development builds.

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

### Configure Trusted Publishing once

1. In GitHub, restrict the `nuget` environment to tags matching `v*`. Set its
   `NUGET_USER` secret to the NuGet.org profile name of the publishing user.
2. On NuGet.org, open [Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)
   from the account menu. Select the intended package owner and allow new packages
   and versions with the exact package pattern `Masmgr.GitCli`.
3. Set repository owner to `masmgr`, repository to `Masmgr.GitCli`, workflow file
   to `publish.yml` and environment to `nuget`. Confirm the policy is active.
   The workflow exchanges GitHub OIDC credentials for a temporary key at release time.

### Publish a stable release

After reviewing the green CI run, create a GitHub release targeting the reviewed
commit. Use a tag matching the project version, such as `v0.1.0`. **Publishing
the release triggers publication to NuGet.org.** Drafts, prereleases, tag pushes
and regular CI runs do not publish packages.

The [publish workflow](../.github/workflows/publish.yml) runs CI again on the tag.
Both OS jobs must pass. The publish job checks for the matching package and
symbols from that run before signing in. The .NET CLI pushes the package and
its adjacent symbol package together. Check the Actions log and NuGet.org
validation status for both files before announcing the release. If publication
fails, check which files NuGet.org accepted before retrying.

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

### Parser mutation tests

The [Parser mutation tests workflow](../.github/workflows/mutation.yml) runs on
Sundays at 19:17 UTC (Monday 04:17 JST). To start a run manually, select
**Actions → Parser mutation tests → Run workflow**. Download the
`parser-mutation-reports` artifact within 14 days for the HTML and JSON reports.
The score is informational. A failing initial test run fails the job.

The job summary shows the score, changes in mutation counts, a trend chart
and the five parser files with the most surviving or uncovered mutations.
The chart includes the current run and up to seven earlier successful runs
on the same branch. Run numbers link to the corresponding Actions runs.
The score includes timeouts as detections and excludes compile errors and
ignored mutations. Compare the timeout counts when reviewing a score change.

The workflow saves the six outcome counts in `parser-mutation-metrics` for
90 days. It uses the read-only Actions token to retrieve prior counts.
The first run establishes a baseline. Missing or expired metrics are skipped,
and a history lookup failure leaves the current results available.
Run `node --test .github/scripts/mutation-summary.test.mjs` from the repository
root to check the summary logic without GitHub credentials.

[Stryker.NET](../tests/Masmgr.GitCli.Tests/stryker-config.json) mutates files in
`src/Masmgr.GitCli/Parsers` and runs .NET 10 tests in the
`Masmgr.GitCli.Tests.Parsers` namespace and classes ending in
`ParserPropertyTests`. To reproduce the run from the repository root, install
the .NET 8 runtime for the pinned tool alongside the build and test SDKs.

```powershell
dotnet tool restore
Set-Location tests/Masmgr.GitCli.Tests
dotnet tool run dotnet-stryker -- --skip-version-check
```

Open the HTML report under `StrykerOutput/<timestamp>/reports/` and check
surviving mutations, uncovered code and compile errors before comparing scores.
