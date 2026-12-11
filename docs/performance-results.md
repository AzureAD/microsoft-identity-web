# Performance benchmarks

The Azure Pipelines `Performance` stage runs **both** BenchmarkDotNet categories:

| Category | Current workload | Environment |
|---|---|---|
| `Offline` | Credential recovery without network access | Windows 2022, .NET 8 |
| `Live` | Certificate-backed token acquisition | Windows 2022, .NET 8 |

Both use the existing authenticated package feed and checkout connection.
GitHub Actions only publishes results: it does not restore packages, run .NET
code, or receive lab credentials. Pull requests cannot run the credentialed stage.

## Adding benchmarks

Add `[BenchmarkCategory("Offline")]` or `[BenchmarkCategory("Live")]` to a class
(or its methods), alongside `[Benchmark]`. The runner selects the category, not
individual classes. All `*-report-full-compressed.json` reports are discovered
recursively and combined into one suite per category/environment. New classes,
methods, and parameter cases need no YAML changes.

Use one BenchmarkDotNet job per environment. `FullName` includes parameter values
but not jobs; duplicate names fail instead of silently merging measurements.
Benchmark names and parameters must be public-safe. Never put credentials,
tenant identifiers, customer information, or internal endpoints in parameters.

## Collection and publication

1. The pipeline checks the existing checkout identity's push access, restores
   exclusively from its existing authenticated feed, then runs each category.
2. `Invoke-BenchmarkRun.ps1` clears stale reports, bounds the process to 1,200
   seconds, checks its exit code, and retains stdout/stderr and raw reports.
   The executable rejects failed, invalid, or empty runs, including partial
   failures with retained measurements.
3. `Merge-BenchmarkReports.ps1` validates every report and publishes only names,
   sample counts, mean latency and standard deviation (nanoseconds). Host data,
   diagnostic output, allocation data, and credentials are not copied.
4. `Publish-BenchmarkInbox.ps1` pushes this aggregate plus source SHA, branch,
   category/profile, run ID, build reason and collection timestamp to
   `gh-pages:benchmarks/inbox`. It uses **only** persisted checkout authentication.
   An actual push denial fails the stage; a dry run is not proof of write access.
   There is no fallback token, service connection, Kusto store, or offline-only mode.
5. The trusted GitHub workflow runs on a schedule or maintainer manual dispatch.
   It validates one pending run per category, verifies its source commit exists,
   and verifies mainline commits are ancestors of `master`. A manual dispatch on
   a non-master branch can consume only that branch's manually queued lab runs,
   never master history. Inbox files are data, never executable code. Publishing
   is serialized.
6. The same pinned `github-action-benchmark` version as MSAL.NET generates the
   history and dashboards. The original source SHA is supplied through `ref`.
   Do not add a push trigger: the action prefers push-event `head_commit` to `ref`.
7. After verifying the data actually reached `gh-pages`, the consumer moves the
   inbox envelope to `benchmarks/published` as public provenance. It requests a
   legacy Pages rebuild using `pages:write`, even if the action reports a regression.
   No repository Pages settings are changed.

Ordinary master CI history lives in `benchmarks/master/offline` and
`benchmarks/master/live`. **Every manual run**, including a manual master run,
uses `benchmarks/lab/<source-sha>/<category>` instead. Existing legacy chart data
is untouched. Dashboards are the `index.html` in each data directory.

Only latency is compared. The alert/failure threshold is **130%** (more than 30%
slower), using the action's previous *different-commit* suite. Allocation data is
available in raw artifacts but is not gated. A first run has no baseline and
does not fail. New benchmark cases start their own chart history.

Regression results are pushed before the action fails; the overall workflow
still fails. Publication failures retain the inbox. A crash after the data push
but before acknowledgement can publish a duplicate on retry; this is the action's
append-only behavior, not an immutable custom run store. A malformed oldest inbox
entry fails closed and needs maintainer investigation; it is not silently discarded.
Each workflow processes at most one run per category; dispatch again to drain a backlog.

## Local commands

After an authorized restore/build, from `benchmark`:

```powershell
& '..\tests\PerformanceTests\Invoke-BenchmarkRun.ps1' `
  -Category Offline -ArtifactsDirectory '.\BenchmarkDotNet.Artifacts\Offline' `
  -RunnerArguments @('run', '-c', 'Release', '-f', 'net8.0', '--no-restore', '--')
```

For already collected reports (this does not certify runner success):

```powershell
pwsh -NoProfile -File .\tests\PerformanceTests\Merge-BenchmarkReports.ps1 `
  -ReportsDirectory .\benchmark\BenchmarkDotNet.Artifacts\Offline `
  -OutputPath .\artifacts\aggregate.json
```

Validation:

```powershell
pwsh -NoProfile -File .\tests\PerformanceTests\Test-BenchmarkPublishing.ps1
pwsh -NoProfile -File .\tests\PerformanceTests\Test-BenchmarkExitCode.ps1
node .\tests\PerformanceTests\Test-BenchmarkAction.cjs .\artifacts\pinned-benchmark-action
```

The action integration test needs a local checkout of
`benchmark-action/github-action-benchmark` at
`cc9ac13ce81036c9b67fcfe2cb95ca366684b9ea`. It runs that actual action's parser,
Git history writer, dashboard generation, and regression gate in a disposable
local Git repository. It makes no remote writes and does not prove that the ADO
installation identity can push or that public Pages rebuilt. Those require
an authorized end-to-end pipeline run.

All scripts require PowerShell 7.4+. Successful scripts exit zero; validation,
process, authentication, and publication failures terminate nonzero. Run each
script using `pwsh -File` when inspecting its process exit code. Raw reports
remain in the `token-acquisition-benchmarks` pipeline artifact on failure.
