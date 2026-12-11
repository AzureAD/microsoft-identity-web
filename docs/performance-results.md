# Performance benchmarks

Azure Pipelines runs benchmarks after changes reach `master`, or on manual runs.
GitHub Actions publishes the results to GitHub Pages. PR builds do not run benchmarks.

## Adding benchmarks

Add `[Benchmark]` methods and select a category on the class or method:

- `[BenchmarkCategory("Offline")]`: runs without lab credentials or external services.
- `[BenchmarkCategory("RequiresLab")]`: needs the configured lab application and credentials.

New classes, methods, and parameter cases need no publishing YAML changes.
Use one BenchmarkDotNet job per environment; duplicate benchmark names are rejected.
Names and parameter values are published, so do not include sensitive information.

## Running locally

After restoring packages from IDDP, run from the `benchmark` directory:

```powershell
dotnet run -c Release -f net8.0 --no-restore -- --anyCategories Offline --filter '*'
```

`RequiresLab` runs in Azure Pipelines with the certificate setup described in
[build instructions](../build/build.md#performance-benchmarks).

## Results

Raw reports and logs are in the ADO build's `token-acquisition-benchmarks` artifact.
Charts on the repository's GitHub Pages site are under `benchmarks/master/offline/`
and `benchmarks/master/requireslab/`. Manual runs use separate
`benchmarks/lab/<source-sha>/<category>/` directories and do not update the master baseline.

The publisher fails when mean execution time increases by more than 30% against the
previous different-commit result, but still saves the result. New benchmarks establish
a baseline on their first run. Allocation diagnostics stay in the raw reports.

## Testing the harness

With PowerShell 7.4+ and a Release benchmark build, run from the repository root:

```powershell
pwsh -NoProfile -File .\tests\PerformanceTests\Test-BenchmarkPublishing.ps1
pwsh -NoProfile -File .\tests\PerformanceTests\Test-BenchmarkExitCode.ps1
node .\tests\PerformanceTests\Test-BenchmarkAction.cjs .\artifacts\pinned-benchmark-action
```

The action test needs a checkout of `benchmark-action/github-action-benchmark` at the
workflow's pinned revision, with its npm dependencies installed, in `artifacts\pinned-benchmark-action`.
