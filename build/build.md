# Structure of the release build

[pipeline-releasebuild.yaml](pipeline-releasebuild.yaml):
- [template-prebuild-code-analysis.yaml](template-prebuild-code-analysis.yaml)
  - 'Run PoliCheck'
  - 'Run CredScan'
  - 'Post Analysis'
- [template-bootstrap-build.yaml](template-bootstrap-build.yaml)
  - [template-install-dotnet-core.yaml](template-install-dotnet-core.yaml)
    - 'Use .Net Core SDK 6'
    - 'Use .Net Core SDK 7'
  - [template-install-nuget.yaml](template-install-nuget.yaml)
- [template-install-keyvault-secrets.yaml](template-install-keyvault-secrets.yaml)
  - 'Azure Key Vault: buildautomation'
  - 'Install Keyvault Secrets'

- [template-restore-build-MSIdentityWeb.yaml](template-restore-build-MSIdentityWeb.yaml) `(BuildPlatform:'$(BuildPlatform)', BuildConfiguration: '$(BuildConfiguration)', MicrosoftIdentityWebVersion: $(MicrosoftIdentityWebVersion))`
  - Build solution Microsoft.Identity.Web.sln and run tests' (.NET Core)
  - [Build](template-restore-build-MSIdentityWeb.yaml) solution Microsoft.Identity.Web.sln netcoreapp3.1 for Roslyn analyzers' (VSBuild@1)
  - 'Component Detection'
- [template-postbuild-code-analysis.yaml](template-postbuild-code-analysis.yaml)
  - 'Run Roslyn Analyzers'
  - 'Check Roslyn Results '
- [template-sign-binary.yaml](template-sign-binary.yaml) - Sign the binaries, requires dotnet core 2.x.
- [template-pack-and-sign-all-nugets.yaml](template-pack-and-sign-all-nugets.yaml)
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.UI')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.MicrosoftGraph')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.MicrosoftGraphBeta')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\ProjectTemplates')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.TokenCache')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.TokenAcquisition')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.Certificate')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.Certificateless')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.OWIN')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.DownstreamApi')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.GraphServiceClient')`
  - [template-pack-nuget.yaml](template-pack-and-sign-nuget.yaml) `('$(Build.SourcesDirectory)\src\Microsoft.Identity.Web.GraphServiceClientBeta')`
  - 'Copy Files from `$(Build.SourcesDirectory)` to: `$(Build.ArtifactStagingDirectory)\packages'`
  - Sign Packages `'('$(Build.ArtifactStagingDirectory)\packages')`
- [template-publish-packages-and-symbols.yaml](template-publish-packages-and-symbols.yaml)
  - 'Verify packages are signed'
  - 'Publish Artifact: packages'
  - 'Publish packages to MyGet'
  - 'Publish packages to VSTS feed'
  - 'Publish symbols'
- [template-publish-analysis-and-cleanup.yaml](template-publish-analysis-and-cleanup.yaml)
  - Publish Security Analysis Logs'
  - 'TSA upload to Codebase: Microsoft Identity Web .NET Stamp: Azure'
  - 'Clean Agent Directories'

## Certificate-backed performance benchmarks

The `Performance` stage in `azure-pipelines.yml` runs the two token acquisition
benchmarks on .NET 8 for `master` builds and manually queued builds. It does not
run for pull requests.

The stage reuses `template-install-dependencies.yaml` to install the `LabAuth`
certificate from Key Vault into `LocalMachine/My`. It selects the certificate
using `BenchmarkCertificateThumbprint` and fails before running benchmarks if
the certificate is missing, lacks a private key, or is outside its validity period.
When rotating the certificate, update both the app registration and this thumbprint.
No Entra client secret is needed.

Packages are restored explicitly from the authenticated IDDP feed only; benchmark
execution disables implicit restore. The benchmark executable returns a nonzero
exit code for empty, invalid, or failed runs, including a failed launch after an
earlier launch produced measurements. Informational commands such as `--help`
and `--list flat` still return success.

After building `benchmark\Benchmarks.csproj` in Release, run the credential-free
exit-code regressions with PowerShell 7.4 or later:

```powershell
pwsh -NoProfile -File .\tests\PerformanceTests\Test-BenchmarkExitCode.ps1
```

These checks cover CLI discovery/help, invalid and empty selections, validation
errors, and a real BenchmarkDotNet report retaining measurements from a successful
launch before a later launch fails. Logs are written to
`artifacts\benchmark-exit-code-tests`.

Reports appear in the build summary and the `token-acquisition-benchmarks`
pipeline artifact, including BenchmarkDotNet logs when execution fails. The
GitHub benchmark workflow is a manual-only entry point with instructions for
queuing the ADO stage; it does not run benchmarks or access credentials. The
existing public chart is no longer updated. Automatic regression comparison is
deferred until an ADO baseline is established, so these runs do not enforce the
previous 130% threshold.

## IdWeb token cache strategy comparisons

The same `Performance` stage has an independent `TokenCacheStrategyBenchmarks`
job. It needs authenticated package restore but no lab certificate or identity
service credentials. It does not depend on the live benchmark job. Both jobs
retain the stage's non-PR, `master`/manual gating.

All acquisitions use `ITokenAcquisition.GetAuthenticationResultForAppAsync`:

| Strategy | Cache | Acquisition behavior |
| --- | --- | --- |
| JSON | IdWeb's built-in `MsalMemoryTokenCacheProvider` | IdWeb/MSAL reads and writes JSON cache partitions |
| Snapshot | Benchmark-only `IMsalTokenCacheProvider` | IdWeb/MSAL restores and creates immutable MSAL snapshots |
| External | Process-local concurrent `AuthenticationResult` dictionary | Hits bypass IdWeb/MSAL; misses and refreshes call IdWeb with MSAL's internal cache disabled |

These are app-only client-credential workloads, using one fixed client/authority,
two tenant partitions and one scope per request. Each partition contains 1, 10,
or 100 synthetic 3,000-character tokens. Audience partitioning is not enabled,
so token count tests the cost of a client/tenant partition containing many
resources. Snapshot and external adapters are benchmark fixtures, not new
production cache providers or supported configuration switches.

Each strategy measures a warm hit, an absent-scope miss, and replacement of an
expired access token (client credentials again, not a refresh-token grant):
27 cases total. External hits include lookup and a five-minute expiry margin.
All cache stores are in-process. HTTP is mocked; no Entra, certificate, network,
Redis, or disk latency is included. This is a single-threaded comparison, not
a concurrency/stampede test. Allocations are bytes per operation, not retained
cache size.

Setup seeds tokens through IdWeb and verifies both tenants and a second hit
pass for every strategy/scenario. It checks returned tokens, scopes, expiry,
exact HTTP and IdWeb/MSAL invocation counts, write counts, and cache contents
after each acquisition. Cold fixtures reset outside timing before each
single-invocation iteration; cleanup requires exactly one token request.
Single-invocation timings can be noisy, so inspect standard deviations and raw
samples rather than treating ratios as performance guarantees.

Run locally from the repository root with .NET 8 runtime and the SDK selected
by `global.json`:

```powershell
dotnet restore .\benchmark\Benchmarks.csproj -p:TargetFrameworks=net8.0 --source https://identitydivision.pkgs.visualstudio.com/_packaging/IDDP/nuget/v3/index.json
dotnet build .\benchmark\Benchmarks.csproj -c Release -f net8.0 --no-restore -p:TargetFrameworks=net8.0
pwsh -NoProfile -File .\tests\PerformanceTests\Test-TokenCacheStrategies.ps1
pwsh -NoProfile -File .\tests\PerformanceTests\Test-BenchmarkExitCode.ps1
dotnet run --project .\benchmark\Benchmarks.csproj -c Release -f net8.0 --no-build --no-restore -- --filter 'Benchmarks.TokenCacheStrategyBenchmarks.*' --exporters json
```

`BenchmarkDotNet.Artifacts\results\idweb-token-cache-strategies.md` contains
one measured-results table (mean, standard deviation, allocated B/op) and a
separate comparison table (speedups and allocation ratios relative to JSON).
The exporter is registered on the shared runner so `--join` with other suites
still produces these tables. Filtered partial selections export measurements
but compare only complete three-strategy groups; separate jobs are never
compared with each other.

The pipeline requires 27 measured cases and publishes the tables to the build
summary. Full JSON, CSV, Markdown, HTML, and BenchmarkDotNet logs are available
in the `idweb-token-cache-strategies` artifact, including logs on failure.
The benchmark runner's existing failure propagation remains in effect.
