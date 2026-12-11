# Performance result storage and comparison

The PowerShell 7.4+ harness in `tests\PerformanceTests` normalizes BenchmarkDotNet
(BDN) full JSON reports into **complete runs**, stores/retrieves them locally or
through explicitly enabled Azure Data Explorer (Kusto) REST calls, and compares
one candidate with one compatible prior run. It has no additional dependencies,
private SDK references, automatic credential acquisition, or provisioning steps.

## Collect and normalize

Create a provenance JSON file **before** running benchmarks:

```json
{
  "RunId": "your-unique-build-and-attempt",
  "BuildId": "your-build-id",
  "Commit": "4313843d7f2dedab4ac5a213ddc38a339d30a244",
  "Branch": "refs/heads/your-branch",
  "Timestamp": "2026-12-09T17:02:27Z",
  "Scenario": "your-controlled-agent-and-workload-profile",
  "ExpectedCases": [
    "Benchmarks.TokenAcquisitionBenchmark.CreateAuthorizationHeaderAsync",
    "Benchmarks.TokenAcquisitionBenchmark.GetTokenAcquirerAsync"
  ]
}
```

Replace the example provenance with the actual originating run/build/commit,
branch, start timestamp (UTC), and scenario. Run IDs must be unique across the
shared store, including retries. `Scenario` should distinguish credential modes,
agent pools, operating conditions, and workload configuration not present in the
BDN host profile. Do not put credentials, user identifiers, or secrets in it.
Do not substitute ingestion time or the harness checkout's commit for provenance.

From `benchmark`, after the existing build/restore:

```powershell
& '..\tests\PerformanceTests\Invoke-BenchmarkRun.ps1' `
  -ProvenancePath '.\provenance.json' `
  -ReportPath '.\BenchmarkDotNet.Artifacts\results\Benchmarks.TokenAcquisitionBenchmark-report-full-compressed.json' `
  -ManifestPath '.\BenchmarkDotNet.Artifacts\runner-manifest.json' `
  -LogDirectory '.\BenchmarkDotNet.Artifacts' `
  -RunnerArguments @('run', '--configuration', 'Release', '--framework', 'net8.0',
    '--no-restore', '--', '--filter', 'Benchmarks.TokenAcquisitionBenchmark.*', '--exporters', 'json')
```

The collector removes stale report/manifest files, checks the actual process exit,
bounds execution to 1,200 seconds by default (`-TimeoutSeconds`, maximum 1,200),
kills its process tree on timeout, and retains stdout/stderr. A nonzero runner
exit, timeout, missing report, or invalid/incomplete report fails without leaving
a success manifest. It relies on the benchmark executable's existing report and
launch-success validation; positive retained BDN statistics alone are insufficient.
Do not wrap the runner in a shell that swallows its exit status.

The manifest binds the checked success to the exact report SHA-256, with
`Runner = {Completed: true, ExitCode: 0, Tool: "checked-process-exit"}`.
It is **not a signature or independent attestation**: trust the producing runner,
its arguments, and artifact access controls. Never reconstruct historical success
evidence from statistics or a report's existence.

From the repository root:

```powershell
.\tests\PerformanceTests\Invoke-PerformanceResults.ps1 -Command Normalize `
  -ReportPath '.\benchmark\BenchmarkDotNet.Artifacts\results\Benchmarks.TokenAcquisitionBenchmark-report-full-compressed.json' `
  -ManifestPath '.\benchmark\BenchmarkDotNet.Artifacts\runner-manifest.json' `
  -OutputPath '.\run.json'
.\tests\PerformanceTests\Invoke-PerformanceResults.ps1 -Command Store `
  -InputPath '.\run.json' -StoreDirectory '.\artifacts\performance-store'
.\tests\PerformanceTests\Invoke-PerformanceResults.ps1 -Command Retrieve `
  -RunId 'your-unique-build-and-attempt' -StoreDirectory '.\artifacts\performance-store' `
  -OutputPath '.\retrieved-run.json'
.\tests\PerformanceTests\Invoke-PerformanceResults.ps1 -Command Compare `
  -InputPath '.\retrieved-run.json' -StoreDirectory '.\artifacts\performance-store' `
  -ThresholdPercent 10 -ReportOnly
```

Each CLI invocation emits JSON. When an output file is requested, its contents
are the same JSON. Run the scripts as separate `pwsh -File` processes when a
calling script must inspect their exit codes.

| Exit | Meaning |
|---|---|
| 0 | Operation succeeded; comparison passed, or report-only regression |
| 1 | Invalid input, failed runner evidence, conflict, configuration/backend error |
| 2 | Regression (comparison without `-ReportOnly`) |
| 3 | Requested run or compatible baseline unavailable, including report-only |

`-ReportOnly` changes only the regression exit code, not `Status: Regression`;
it never converts errors or missing baselines into success.

## Version 1 envelope contract

The stored document is `{ "Payload": { ... }, "PayloadHash": "<sha256>" }`.
Hashes are lowercase SHA-256 over UTF-8 compact canonical JSON: object keys
sorted ordinally, array order preserved, no trailing newline. Unknown envelope
fields, bad hashes, duplicate JSON properties, unsupported versions, malformed
units, nonfinite/negative metrics, and nonintegral/zero sample counts fail.

`Payload` contains:

| Field | Contract |
|---|---|
| `SchemaVersion` | Integer `1` |
| `Provenance` | The seven fields from the caller provenance above, retained |
| `Evidence` | `Runner` checked completion plus exact `ReportSha256` |
| `Profile` | `Host`, `Scenario`, and sorted `CaseIds` |
| `ProfileId` | Canonical hash of `Profile` |
| `Cases` | Nonempty, unique, complete cases, sorted by `CaseId` |

Host compatibility includes BDN version, OS version, processor name/counts,
runtime, architecture, debugger/JIT flags, build configuration, and .NET CLI version. `Scenario`
must capture remaining relevant environmental controls. These fields cannot
prove that a shared agent is otherwise isolated from noise.

Each case has `Identity = {FullName, Parameters, Job}`, where `Job` is the BDN
`DisplayInfo` descriptor following `": "`. `CaseId` is the identity hash.
Metrics are `Samples`, `Mean`, `StandardDeviation`, `TimeUnit: "ns"`,
`AllocatedBytes`, `AllocationUnit: "bytes/op"`. BDN full JSON time statistics are
nanoseconds. Original sample values must be finite/positive and match `N`.
Absent memory diagnostics produce `AllocatedBytes: null`, **not zero**.
No hard-coded benchmark list is used in the normalizer.

`ExpectedCases` must be established by the trusted producer independently of
the results. Unparameterized, single-job methods may use full method names.
For parameterized or multi-job cases, list **every exact** `case:<CaseId>`
selector instead; a method-name wildcard is deliberately insufficient. Case IDs
can be computed from the independently known/discovered identities:

```powershell
Import-Module .\tests\PerformanceTests\PerformanceResults.psm1
$identity = @{ FullName = 'Example.Benchmarks.Method'; Parameters = 'Size=10';
  Job = 'the exact BDN job descriptor' }
$selector = 'case:' + (Get-ResultHash $identity)
```

Missing expected selectors, extra cases, duplicate identities, missing profiles,
or partial/failed-run evidence reject the whole run. Baseline compatibility
requires the exact host/scenario/case-identity profile, not merely matching names.

## Replay and baseline rules

Local storage uses one immutable JSON file per hashed RunId. Identical replay
returns `Replay`; the same RunId with another payload is an error. Malformed or
partially written store files fail closed, not as an empty/passing history.
Use a dedicated store directory; do not put unrelated JSON there.

Comparison validates and deduplicates all retrieved runs before selecting the
latest compatible run **strictly earlier** than the candidate. It excludes the
candidate RunId, incompatible environments/jobs/case sets, and equal/future
timestamps. Equal baseline timestamps break ties by ordinal RunId ascending.
It never assembles a baseline from individual cases across runs. Replays do not
weight or average results.

Time/allocation regressions are increases strictly greater than the threshold.
A zero-byte baseline followed by positive allocation is a regression. Missing
allocation on either side is explicitly `AllocationStatus: Unavailable`, with
null percentage; timing can still pass or regress. Overall `Pass` means no
available metric regressed, **not** that unavailable allocation was measured.
No eligible prior run produces `Status: Unavailable`, distinct from `Pass`,
`Regression`, and CLI `Error`.

## Optional Kusto integration (not enabled in CI)

An authorized owner must create a dedicated table manually. The harness never
provisions or changes tables, policies, service connections, shared settings, or
credentials. This public-safe schema uses one row per complete envelope:

```kusto
.create table PerformanceRuns (
  RunId: string,
  PayloadHash: string,
  Timestamp: datetime,
  ProfileId: string,
  Envelope: dynamic
)
```

The REST body uses named JSON fields (`multijson`); no ingestion mapping is
required. Choose your own validated table identifier. Preserve the envelope's
original timestamp and provenance; do not use ingestion time as run time.
Respect ADX dynamic-value and request-size limits; do not store raw samples or
the full BDN measurement log in the envelope.

Create a local caller-owned configuration (do not check environment details or
tokens into the repository):

```json
{
  "Endpoint": "https://example.invalid",
  "Database": "ExampleDatabase",
  "Table": "PerformanceRuns",
  "TokenEnvironmentVariable": "IDWEB_PERF_KUSTO_TOKEN"
}
```

`Endpoint` must be the HTTPS **engine/query origin**, without a path, query,
userinfo, fragment, or non-443 port. For ingestion here use that same engine
endpoint, not a queued-ingestion endpoint. The table must match
`[A-Za-z][A-Za-z0-9_]{0,127}`. The database is a JSON request field; it is not
interpolated into query text.

Acquire a bearer token outside this tool through your authorized,
noninteractive mechanism, for the intended cluster audience. Set it in the
configured environment variable only for the process lifetime, then remove it.
The tool does not invoke Azure CLI, managed identity, credential discovery,
interactive login, or a token broker. Assign only the needed database/table
query and ingestion permissions to the caller.

Use the same commands with `-Backend Kusto -EnableRemote
-ConfigurationPath '.\your-kusto-config.json'` instead of `-StoreDirectory`.
There is **no remote fallback** or remote call without explicit opt-in.
Queries use `/v1/rest/query`, typed `declare query_parameters` and separate
`properties.Parameters`. Compatible-history queries are bounded by ProfileId
and candidate timestamp. Requests have 60-second timeouts and disallow redirects.
HTTP errors, error payloads, unexpected result shapes and QueryStatus severity
<= 2 (including truncation/partial query failures) are failures, never empty
history or a passing comparison.

Storage first queries the RunId for replay/conflict, then submits one complete
row to `/v1/rest/mgmt` with `.ingest inline ... with (format='multijson')`.
It requires an acknowledged nonzero `ExtentId`. `Submitted` is not a claim that
a subsequent query has verified visibility; retrieve the run and compare hashes
before relying on it. Inline ingestion is explicitly a **small-volume prototype**
path, not SDK-equivalent or recommended high-volume production ingestion.
An authorized production integration should use an appropriate ingestion SDK
or pipeline separately.

ADX ingestion and queries are not a transactional uniqueness constraint:
concurrent identical submissions or uncertain request outcomes may create
physical duplicates. Retrieval deterministically collapses identical RunIds and
rejects conflicting payloads. Serialize producers per RunId, and retain source
artifacts to reconcile ambiguous ingestion failures; never retry with a changed
payload under the same RunId.

**No live Kusto integration was exercised for this change.** Schema deployment,
cluster-specific permissions/authentication, service limits, and eventual
visibility require a later authorized integration test. Offline transport tests
verify request/auth/query/error contracts, not actual service behavior.

## Pipeline and offline validation

The existing non-PR performance stage now publishes checked runner evidence,
caller provenance, and `performance-run.json` beside the BDN artifacts. Its
existing failure propagation and PR credential boundary remain intact. No Kusto
endpoint, token, service connection, or remote storage step is enabled.

Run the dependency-free CLI/collector/transport suite from the repository root:

```powershell
pwsh -NoProfile -File .\tests\PerformanceTests\Test-PerformanceResults.ps1
```

It executes normalize -> store -> retrieve -> compare through separate public
CLI processes; checks malformed/partial reports, replays/conflicts, provenance,
baseline availability/compatibility, report-only behavior, and fake REST
transport contracts. It uses a checked **fixture-copy process**, not a live
benchmark. Logs and replay artifacts go under
`artifacts\performance-results-tests` (override `-ArtifactsDirectory`).

The neighboring existing runner regression suite can run with a previously
built Release benchmark assembly, without live benchmark execution:

```powershell
pwsh -NoProfile -File .\tests\PerformanceTests\Test-BenchmarkExitCode.ps1
```

See `tests\PerformanceTests\Fixtures\README.md` for the genuine fixture's source,
sanitization and limitations.
