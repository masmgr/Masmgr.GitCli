# AGENTS.md

Guidelines for AI coding agents and contributors working on **Masmgr.GitCli**.

## Project Overview

`Masmgr.GitCli` is a `.NET Standard 2.0` / `.NET Framework 4.8` compatible C# wrapper around the Git CLI, powered by `CliWrap` and designed as a replacement for `LibGit2Sharp`.

- **Library**: `src/Masmgr.GitCli/Masmgr.GitCli.csproj` — multi-targets `netstandard2.0;net10.0` (only runtime dependency: `CliWrap`, plus `Microsoft.Bcl.AsyncInterfaces` on `netstandard2.0`).
- **Tests**: `tests/Masmgr.GitCli.Tests/Masmgr.GitCli.Tests.csproj` — multi-targets `net10.0;net48` (using `Microsoft.NETFramework.ReferenceAssemblies.net48`, `xUnit`, `FsCheck.Xunit`, and `coverlet.collector`).
- **Minimum Git CLI**: Git **2.23+** (Git **2.27+** for `commit-graph --changed-paths`; Git **2.31+** for `repack --geometric`).

## Repository Structure

See [Architecture](docs/architecture.md) for command flow, access modes, and executor boundaries.

```text
src/Masmgr.GitCli/
  Credentials/   # UsernamePasswordCredentials (origin-scoped Git credential helper), SshKeyCredentials (GIT_SSH_COMMAND)
  Exceptions/    # GitException hierarchy and GitExceptionClassifier
  Execution/     # IGitCommandExecutor, CliWrapGitCommandExecutor, SyncRunner, GitCommandSanitizer
  Internal/      # Guard argument validation helpers
  Models/        # Immutable domain models (Commit, Branch, Tag, ObjectId, RepositoryStatus, etc.)
  Operations/    # Feature facades (Index, Commit, Branch, Tag, Diff, Object, Maintenance, Network, etc.)
  Options/       # Strongly-typed option classes for commands
  Parsers/       # Machine-readable Git CLI output parsers and ParserPrimitives
  IGitRepository.cs / GitRepository.cs

tests/Masmgr.GitCli.Tests/
  Execution/     # Mock executor argument tests, timeouts, cancellation, credential script tests
  Integration/   # Real Git CLI scenarios grouped by feature, concurrency and scale tests
  Parsers/       # Example-based parser tests grouped by Git output format
  Properties/    # FsCheck round trips by feature, parser robustness and stateful models
```

## Mandatory Engineering Conventions

### 1. `.NET Standard 2.0` & `.NET Framework 4.8` Compatibility
- Keep `src/Masmgr.GitCli` strictly compatible with `netstandard2.0`:
  - Avoid APIs unavailable in `netstandard2.0` (e.g. `string.Contains(string, StringComparison)`, `string.Split(char, StringSplitOptions)`, `ArgumentNullException.ThrowIfNull`, `HashCode`, `Index`/`Range`).
  - Use `Guard.NotNull` / `Guard.NotNullOrWhiteSpace` and `ParserPrimitives` shared separator arrays (`static readonly char[]`).
- Always append `.ConfigureAwait(false)` to every `await` in library code (`CA2007` is enforced).
- Provide both `*Async(..., CancellationToken cancellationToken = default)` and a synchronous counterpart routed through `SyncRunner.Run(...)` to prevent deadlocks under `.NET Framework 4.8` UI `SynchronizationContext`.

### 2. Git CLI Invocation & Security
- Route repository commands through `GitRepositoryContext`. Use `QueryAsync` for known reads and `RunExclusiveAsync` for mutations, raw commands, and uncertain effects. For compound operations, use `AcquireReadAsync` or `AcquireExclusiveAsync` and pass `lease.Context` to each step.
- Supply operation-specific environment settings on the request. Both status forms use `StatusQuery` to disable optional index locks under a read lease.
- Rely on `CliWrapGitCommandExecutor` defaults (`core.quotepath=false`, `i18n.logOutputEncoding=utf-8`, `color.ui=false`, `LC_ALL=C`, `GIT_TERMINAL_PROMPT=0`).
- Prefer machine-readable plumbing flags (`--porcelain=v2`, `-z`, `for-each-ref`, `--list --null`, `cat-file --batch`, `blame --line-porcelain`, `worktree list --porcelain`).
- For raw binary file retrieval, use `IGitCommandExecutor.ExecuteBinaryAsync` (never decode binary payloads through UTF-8 strings).
- Never pass secrets in command-line arguments. Always classify manual non-zero failures through `GitRepositoryContext.CreateClassifiedException` so `GitCommandSanitizer` masks embedded URL credentials.
- Use `--` path/argument separators where user-supplied paths or URLs could start with `-`.

### 3. Code Quality, Analyzers, and Documentation
- `Directory.Build.props` enforces:
  - `<Nullable>enable</Nullable>`
  - `<EnableNETAnalyzers>true</EnableNETAnalyzers>`
  - `<AnalysisLevel>latest-recommended</AnalysisLevel>`
  - `<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>`
  - `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`
- `.editorconfig` sets the severity of `CA1501`, `CA1502`, `CA1505`, and `CA1506`. `Directory.Build.props` loads the thresholds from `CodeMetricsConfig.txt`. Keep methods small and focused.
- `CS1591` is enabled on `src/Masmgr.GitCli`: **all public types, methods, properties, and enum members must have concise English XML documentation comments** (`/// <summary>...` or `/// <inheritdoc />`).
- `Microsoft.CodeAnalysis.PublicApiAnalyzers` tracks the public API surface in `src/Masmgr.GitCli/PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`. Update `PublicAPI.Unshipped.txt` whenever adding or modifying public APIs.
- All documentation (`README.md`, `AGENTS.md`, XML comments) must be written in English.

## Verification Commands

Always run formatting, build, and tests before committing:

```powershell
# Format code according to .editorconfig
dotnet format Masmgr.GitCli.sln --no-restore

# Build in Release (verifies analyzers, complexity gates, and CS1591 XML docs)
dotnet build Masmgr.GitCli.sln -c Release

# Run full test suite (unit, FsCheck PBT, integration, concurrency, scale, stateful PBT)
dotnet test Masmgr.GitCli.sln -c Release

# Optional: run specific test categories
dotnet test Masmgr.GitCli.sln -c Release --filter "Category=Concurrency"
dotnet test Masmgr.GitCli.sln -c Release --filter "Category=Scale"
dotnet test Masmgr.GitCli.sln -c Release --filter "Category=StatefulPBT"

# Collect Cobertura code coverage
dotnet test Masmgr.GitCli.sln --collect:"XPlat Code Coverage" --settings coverlet.runsettings --results-directory TestResults
```

## Testing Expectations

When adding a new Git command or parser:
1. Add parser unit tests and include the parser in `ParserPropertyTests.AllParsers_NeverCrashOnArbitraryStrings`.
2. Add mock `IGitCommandExecutor` argument tests to the matching `Execution/*CommandTests.cs` file. Keep cross-feature checks in `CommandArgumentBuilderTests` and synchronous command sequences in `SyncWrapperTests`.
3. Add a real Git CLI integration test using `TempDirectory` in the matching feature suite.
4. Ensure `dotnet build -c Release` succeeds with 0 warnings / 0 errors and all tests pass.
