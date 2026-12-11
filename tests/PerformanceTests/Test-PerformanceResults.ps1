#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

param(
    [string]$ArtifactsDirectory = (Join-Path $PSScriptRoot '..\..\artifacts\performance-results-tests')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'PerformanceResults.psm1') -Force
$null = New-Item -ItemType Directory -Path $ArtifactsDirectory -Force
$ArtifactsDirectory = (Resolve-Path -LiteralPath $ArtifactsDirectory).Path
$fixture = Join-Path $PSScriptRoot 'Fixtures\token-acquisition.bdn.json'
$cli = Join-Path $PSScriptRoot 'Invoke-PerformanceResults.ps1'
$collector = Join-Path $PSScriptRoot 'Invoke-BenchmarkRun.ps1'
$script:passed = 0

function Assert-True {
    param([bool]$Condition, [string]$Name)
    if (-not $Condition) { throw "FAIL $Name" }
    $script:passed++
    Write-Output "PASS $Name"
}

function Assert-Throws {
    param([scriptblock]$Action, [string]$Name)
    $threw = $false
    try { $null = & $Action } catch { $threw = $true }
    Assert-True $threw $Name
}

function Write-Json {
    param([string]$Name, $Value)
    $path = Join-Path $ArtifactsDirectory $Name
    Set-Content -LiteralPath $path -Value (Get-CanonicalJson $Value) -Encoding utf8NoBOM
    return $path
}

function Copy-Json {
    param($Value)
    $path = Write-Json 'clone.json' $Value
    return Read-ResultJson $path
}

function Invoke-Child {
    param([string]$Name, [string[]]$Arguments, [int]$Expected = 0)
    $info = [Diagnostics.ProcessStartInfo]::new((Get-Command pwsh).Source)
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($arg in @('-NoProfile', '-NonInteractive') + $Arguments) { $info.ArgumentList.Add($arg) }
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(30000)) { $process.Kill($true); $process.WaitForExit(); throw "$Name timed out." }
        Set-Content -LiteralPath (Join-Path $ArtifactsDirectory "$Name.stdout.log") -Value $stdout.GetAwaiter().GetResult()
        Set-Content -LiteralPath (Join-Path $ArtifactsDirectory "$Name.stderr.log") -Value $stderr.GetAwaiter().GetResult()
        Assert-True ($process.ExitCode -eq $Expected) "$Name exit $Expected (actual $($process.ExitCode))"
    }
    finally {
        if (-not $process.HasExited) { $process.Kill($true); $process.WaitForExit() }
        $process.Dispose()
    }
}

# Arrange: the fixture contains genuine BDN statistics, not historical success evidence.
# The replay child only copies a report; its checked exit is test evidence, not a benchmark run.
$report = Read-ResultJson $fixture
$provenance = [ordered]@{
    RunId = 'offline-baseline'; BuildId = 'offline-fixture-replay'
    Commit = '4313843d7f2dedab4ac5a213ddc38a339d30a244'
    Branch = 'refs/heads/offline-fixture'; Timestamp = '2026-12-09T17:02:27Z'
    Scenario = 'offline-fixture-replay-only'
    ExpectedCases = @($report.Benchmarks | ForEach-Object { $_.FullName })
}
$provenancePath = Write-Json 'provenance.json' $provenance
$reportPath = Join-Path $ArtifactsDirectory 'report.json'
$manifestPath = Join-Path $ArtifactsDirectory 'manifest.json'
$fakeRunner = Join-Path $ArtifactsDirectory 'fixture-runner.ps1'
Set-Content -LiteralPath $fakeRunner -Value 'param($Source, $Destination, [int]$Code = 0); Copy-Item -LiteralPath $Source -Destination $Destination -Force; exit $Code'

# Act: run the real collector with a checked replay process and invoke every public CLI operation.
& $collector -ProvenancePath $provenancePath -ReportPath $reportPath -ManifestPath $manifestPath `
    -LogDirectory $ArtifactsDirectory -Executable (Get-Command pwsh).Source `
    -RunnerArguments @('-NoProfile', '-File', $fakeRunner, $fixture, $reportPath)
Assert-True (Test-Path -LiteralPath $manifestPath) 'collector writes success manifest'
$baselinePath = Join-Path $ArtifactsDirectory 'baseline.json'
Invoke-Child 'normalize' @('-File', $cli, '-Command', 'Normalize', '-ReportPath', $reportPath, '-ManifestPath', $manifestPath, '-OutputPath', $baselinePath)
$baseline = Read-ResultJson $baselinePath
Assert-True ($baseline.Payload.Cases.Count -eq 2) 'genuine cases normalized'
Assert-True ($baseline.Payload.Provenance.Commit -ceq $provenance.Commit -and
    $baseline.Payload.Provenance.Timestamp -ceq $provenance.Timestamp -and
    $baseline.Payload.Provenance.BuildId -ceq $provenance.BuildId) 'original provenance preserved'
$store = Join-Path $ArtifactsDirectory 'store'
if (Test-Path -LiteralPath $store) { Remove-Item -LiteralPath $store -Recurse -Force }
Invoke-Child 'store' @('-File', $cli, '-Command', 'Store', '-InputPath', $baselinePath, '-StoreDirectory', $store)
Invoke-Child 'replay' @('-File', $cli, '-Command', 'Store', '-InputPath', $baselinePath, '-StoreDirectory', $store)
Assert-True (@(Get-ChildItem -LiteralPath $store -Filter '*.json').Count -eq 1) 'replay is idempotent'
$retrievedPath = Join-Path $ArtifactsDirectory 'retrieved.json'
Invoke-Child 'retrieve' @('-File', $cli, '-Command', 'Retrieve', '-RunId', 'offline-baseline', '-StoreDirectory', $store, '-OutputPath', $retrievedPath)
Assert-True ((Read-ResultJson $retrievedPath).PayloadHash -ceq $baseline.PayloadHash) 'retrieval preserves envelope'
Assert-True ((Get-ResultHash @{ x = 1.0; y = -0.0 }) -ceq
    (Get-ResultHash @{ y = 0; x = 1 })) 'numeric JSON representation does not change hash'
$candidate = Copy-Json $baseline
$candidate.Payload.Provenance.RunId = 'offline-candidate'
$candidate.Payload.Provenance.Timestamp = '2026-12-09T18:02:27Z'
$candidate.Payload.Cases[0].Mean *= 1.25
$candidate.PayloadHash = Get-ResultHash $candidate.Payload
$candidatePath = Write-Json 'candidate.json' $candidate
Invoke-Child 'compare-regression' @('-File', $cli, '-Command', 'Compare', '-InputPath', $candidatePath, '-StoreDirectory', $store) 2
Invoke-Child 'compare-report-only' @('-File', $cli, '-Command', 'Compare', '-InputPath', $candidatePath, '-StoreDirectory', $store, '-ReportOnly')
$comparison = Compare-PerformanceRuns $candidate @($baseline, $baseline, $candidate)
Assert-True ($comparison.Status -eq 'Regression' -and $comparison.BaselineRunId -eq 'offline-baseline') 'complete prior baseline excludes candidate and duplicates'
Invoke-Child 'compare-unavailable' @('-File', $cli, '-Command', 'Compare', '-InputPath', $baselinePath, '-StoreDirectory', $store, '-ReportOnly') 3
Invoke-Child 'retrieve-unavailable' @('-File', $cli, '-Command', 'Retrieve', '-RunId', 'missing', '-StoreDirectory', $store) 3
Invoke-Child 'remote-opt-in' @('-File', $cli, '-Command', 'Retrieve', '-RunId', 'missing', '-Backend', 'Kusto') 1

# Assert malformed/partial reports cannot be promoted merely because statistics remain.
$manifest = Read-ResultJson $manifestPath
$mutations = [ordered]@{
    'missing-case' = { param($r) $r.Benchmarks = @($r.Benchmarks[0]) }
    'duplicate-case' = { param($r) $r.Benchmarks += $r.Benchmarks[0] }
    'zero-mean' = { param($r) $r.Benchmarks[0].Statistics.Mean = 0 }
    'missing-statistics' = { param($r) $r.Benchmarks[0].Statistics = $null }
    'invalid-count' = { param($r) $r.Benchmarks[0].Statistics.N = 1.5 }
    'mismatched-count' = { param($r) $r.Benchmarks[0].Statistics.N = 1 }
    'negative-sample' = { param($r) $r.Benchmarks[0].Statistics.OriginalValues[0] = -1 }
    'string-metric' = { param($r) $r.Benchmarks[0].Statistics.Mean = 'NaN' }
    'invalid-host' = { param($r) $r.HostEnvironmentInfo.Remove('RuntimeVersion') }
}
foreach ($name in $mutations.Keys) {
    $bad = Copy-Json $report
    $null = & $mutations[$name] $bad
    $badPath = Write-Json 'bad-report.json' $bad
    $evidence = Copy-Json $manifest
    $evidence.ReportSha256 = (Get-FileHash -LiteralPath $badPath).Hash.ToLowerInvariant()
    $badManifestPath = Write-Json 'bad-manifest.json' $evidence
    Assert-Throws { ConvertTo-PerformanceRun $badPath $badManifestPath } $name
}
$evidence = Copy-Json $manifest
$evidence.Runner.ExitCode = 1
$badManifestPath = Write-Json 'failed-manifest.json' $evidence
Assert-Throws { ConvertTo-PerformanceRun $reportPath $badManifestPath } 'failed-run-positive-statistics'
$evidence.Runner.ExitCode = 0
$evidence.Runner.Completed = $false
$badManifestPath = Write-Json 'partial-manifest.json' $evidence
Assert-Throws { ConvertTo-PerformanceRun $reportPath $badManifestPath } 'incomplete-run-positive-statistics'
Invoke-Child 'normalize-partial-rejected' @('-File', $cli, '-Command', 'Normalize',
    '-ReportPath', $reportPath, '-ManifestPath', $badManifestPath) 1
Assert-Throws { ConvertTo-PerformanceRun $fixture $badManifestPath } 'report-hash-binding'
$withoutAllocation = Copy-Json $report
$withoutAllocation.Benchmarks[0].Memory = $null
$missingPath = Write-Json 'missing-allocation.json' $withoutAllocation
$evidence = Copy-Json $manifest
$evidence.ReportSha256 = (Get-FileHash -LiteralPath $missingPath).Hash.ToLowerInvariant()
$missingManifest = Write-Json 'missing-allocation-manifest.json' $evidence
$missingRun = ConvertTo-PerformanceRun $missingPath $missingManifest
Assert-True (@($missingRun.Payload.Cases | Where-Object { $null -eq $_.AllocatedBytes }).Count -eq 1) 'missing allocation stays null'
$missingRun.Payload.Provenance.RunId = 'missing-allocation'
$missingRun.Payload.Provenance.Timestamp = '2026-12-09T19:02:27Z'
$missingRun.PayloadHash = Get-ResultHash $missingRun.Payload
$missingComparison = Compare-PerformanceRuns $missingRun @($baseline)
Assert-True (@($missingComparison.Cases | Where-Object { $_.AllocationStatus -eq 'Unavailable' }).Count -eq 1) 'missing allocation comparison is explicit'
$conflict = Copy-Json $baseline
$conflict.Payload.Cases[0].Mean *= 2
$conflict.PayloadHash = Get-ResultHash $conflict.Payload
Assert-Throws { Save-LocalPerformanceRun $conflict $store } 'same-run-conflict'
Assert-Throws { Compare-PerformanceRuns $candidate @($baseline, $conflict) } 'conflicting-baseline'
$invalidUnit = Copy-Json $baseline
$invalidUnit.Payload.Cases[0].TimeUnit = 'ms'
$invalidUnit.PayloadHash = Get-ResultHash $invalidUnit.Payload
Assert-Throws { Assert-PerformanceRun $invalidUnit } 'invalid-envelope-unit'
$invalidVersion = Copy-Json $baseline
$invalidVersion.Payload.SchemaVersion = '1'
$invalidVersion.PayloadHash = Get-ResultHash $invalidVersion.Payload
Assert-Throws { Assert-PerformanceRun $invalidVersion } 'string-schema-version-rejected'
$invalidHash = Copy-Json $baseline
$invalidHash.PayloadHash = $true
Assert-Throws { Assert-PerformanceRun $invalidHash } 'boolean-hash-rejected'
$invalidUnit = Copy-Json $baseline
$invalidUnit.Payload.Cases[0].TimeUnit = $true
$invalidUnit.PayloadHash = Get-ResultHash $invalidUnit.Payload
Assert-Throws { Assert-PerformanceRun $invalidUnit } 'boolean-unit-rejected'
$nonfinite = Copy-Json $baseline
$nonfinite.Payload.Cases[0].Mean = [double]::PositiveInfinity
$nonfinite.PayloadHash = Get-ResultHash $nonfinite.Payload
Assert-Throws { Assert-PerformanceRun $nonfinite } 'nonfinite-metric'
$incompatible = Copy-Json $baseline
$incompatible.Payload.Provenance.RunId = 'incompatible'
$incompatible.Payload.Profile.Host.RuntimeVersion = '.NET incompatible'
$incompatible.Payload.ProfileId = Get-ResultHash $incompatible.Payload.Profile
$incompatible.PayloadHash = Get-ResultHash $incompatible.Payload
Assert-True ((Compare-PerformanceRuns $candidate @($incompatible)).Status -eq 'Unavailable') 'incompatible runtime excluded'
$future = Copy-Json $baseline
$future.Payload.Provenance.RunId = 'future'
$future.Payload.Provenance.Timestamp = '2026-12-10T00:00:00Z'
$future.PayloadHash = Get-ResultHash $future.Payload
Assert-True ((Compare-PerformanceRuns $candidate @($future)).Status -eq 'Unavailable') 'future baseline excluded'
$tie = Copy-Json $baseline
$tie.Payload.Provenance.RunId = 'a-first'
$tie.PayloadHash = Get-ResultHash $tie.Payload
Assert-True ((Compare-PerformanceRuns $candidate @($baseline, $tie)).BaselineRunId -eq 'a-first') 'deterministic timestamp tie'
$newer = Copy-Json $baseline
$newer.Payload.Provenance.RunId = 'newer'
$newer.Payload.Provenance.Timestamp = '2026-12-09T17:59:00Z'
$newer.PayloadHash = Get-ResultHash $newer.Payload
Assert-True ((Compare-PerformanceRuns $candidate @($baseline, $newer)).BaselineRunId -eq 'newer') 'latest compatible prior run selected'
$passing = Copy-Json $baseline
$passing.Payload.Provenance.RunId = 'passing'
$passing.Payload.Provenance.Timestamp = '2026-12-09T19:00:00Z'
$passing.PayloadHash = Get-ResultHash $passing.Payload
Assert-True ((Compare-PerformanceRuns $passing @($baseline)).Status -eq 'Pass') 'unchanged complete run passes'
$zeroAllocation = Copy-Json $baseline
$zeroAllocation.Payload.Cases[0].AllocatedBytes = 0
$zeroAllocation.PayloadHash = Get-ResultHash $zeroAllocation.Payload
$allocationComparison = Compare-PerformanceRuns $passing @($zeroAllocation)
Assert-True (@($allocationComparison.Cases | Where-Object { $_.AllocationStatus -eq 'Regression' }).Count -eq 1) 'positive allocation after zero baseline regresses'
$parameterized = Copy-Json $report
$parameterized.Benchmarks[0].Parameters = 'Size=10'
$identity = @{
    FullName = $parameterized.Benchmarks[0].FullName
    Parameters = $parameterized.Benchmarks[0].Parameters
    Job = ($parameterized.Benchmarks[0].DisplayInfo -split ': ', 2)[1]
}
$parameterizedPath = Write-Json 'parameterized.json' $parameterized
$parameterizedManifest = Copy-Json $manifest
$parameterizedManifest.ReportSha256 = (Get-FileHash -LiteralPath $parameterizedPath).Hash.ToLowerInvariant()
$parameterizedManifestPath = Write-Json 'parameterized-manifest.json' $parameterizedManifest
Assert-Throws { ConvertTo-PerformanceRun $parameterizedPath $parameterizedManifestPath } 'parameterized name wildcard rejected'
$parameterizedManifest.Provenance.ExpectedCases[0] = 'case:' + (Get-ResultHash $identity)
$parameterizedManifestPath = Write-Json 'parameterized-manifest.json' $parameterizedManifest
$parameterizedRun = ConvertTo-PerformanceRun $parameterizedPath $parameterizedManifestPath
Assert-True ($parameterizedRun.Payload.Cases.Count -eq 2) 'exact parameterized case accepted'
$parameterized.Benchmarks = @($parameterized.Benchmarks[1])
$parameterizedPath = Write-Json 'partial-parameterized.json' $parameterized
$parameterizedManifest.ReportSha256 = (Get-FileHash -LiteralPath $parameterizedPath).Hash.ToLowerInvariant()
$parameterizedManifestPath = Write-Json 'partial-parameterized-manifest.json' $parameterizedManifest
Assert-Throws { ConvertTo-PerformanceRun $parameterizedPath $parameterizedManifestPath } 'missing exact parameterized case rejected'
Assert-Throws { Compare-PerformanceRuns $candidate @($baseline) ([double]::NaN) } 'invalid-threshold'
Set-Content -LiteralPath (Join-Path $ArtifactsDirectory 'duplicate-property.json') -Value '{"a":1,"a":2}'
Assert-Throws { Read-ResultJson (Join-Path $ArtifactsDirectory 'duplicate-property.json') } 'duplicate-json-property'
Invoke-Child 'failed-collector' @('-Command', "& '$collector' -ProvenancePath '$provenancePath' -ReportPath '$reportPath' -ManifestPath '$manifestPath' -LogDirectory '$ArtifactsDirectory' -Executable '$((Get-Command pwsh).Source)' -RunnerArguments @('-NoProfile','-File','$fakeRunner','$fixture','$reportPath','1')") 1
Assert-True (-not (Test-Path -LiteralPath $manifestPath)) 'failed collector removes stale success evidence'
$timeoutRunner = Join-Path $ArtifactsDirectory 'timeout-runner.ps1'
Set-Content -LiteralPath $timeoutRunner -Value 'Start-Sleep -Seconds 30'
Assert-Throws {
    & $collector -ProvenancePath $provenancePath -ReportPath $reportPath -ManifestPath $manifestPath `
        -LogDirectory $ArtifactsDirectory -Executable (Get-Command pwsh).Source `
        -RunnerArguments @('-NoProfile', '-File', $timeoutRunner) -TimeoutSeconds 1
} 'collector timeout fails and cleans up'
Assert-True (-not (Test-Path -LiteralPath $manifestPath)) 'timeout cannot leave success evidence'

# Fake transport checks real request construction without authentication or network access.
$configPath = Write-Json 'kusto.json' @{
    Endpoint = 'https://example.invalid'; Database = 'ExampleDatabase'; Table = 'PerformanceRuns'
    TokenEnvironmentVariable = 'IDWEB_PERF_TEST_TOKEN'
}
$config = Read-KustoConfiguration $configPath
$savedToken = [Environment]::GetEnvironmentVariable('IDWEB_PERF_TEST_TOKEN')
try {
    [Environment]::SetEnvironmentVariable('IDWEB_PERF_TEST_TOKEN', $null)
    Assert-Throws { Get-KustoPerformanceRuns -Configuration $config -RunId 'x' -Transport { throw 'must not run' } } 'missing runtime auth'
    [Environment]::SetEnvironmentVariable('IDWEB_PERF_TEST_TOKEN', 'offline-test-not-a-credential')
    $script:requests = @()
    $script:remoteRuns = @()
    $transport = {
        param($request)
        $script:requests += $request
        $body = $request.Body | ConvertFrom-Json -AsHashtable
        if ($request.Uri.EndsWith('/v1/rest/mgmt')) {
            return @{ Tables = @(@{ Columns = @(@{ ColumnName = 'ExtentId' }); Rows = ,@('11111111-1111-1111-1111-111111111111') }) }
        }
        $rows = @(foreach ($r in $script:remoteRuns) { ,@((Get-CanonicalJson $r)) })
        return @{ Tables = @(@{ TableName = 'Table_0'; Columns = @(@{ ColumnName = 'Envelope'; DataType = 'dynamic' }); Rows = $rows }) }
    }
    Assert-True ((Save-KustoPerformanceRun $baseline $config $transport) -eq 'Submitted') 'remote complete-run ingestion submitted'
    Assert-True ($script:requests.Count -eq 2 -and $script:requests[0].Uri.EndsWith('/v1/rest/query') -and
        $script:requests[1].Uri.EndsWith('/v1/rest/mgmt')) 'query and management routes'
    Assert-True ($script:requests[1].Headers.Authorization -ceq 'Bearer offline-test-not-a-credential') 'runtime bearer header'
    $ingest = $script:requests[1].Body | ConvertFrom-Json -AsHashtable
    Assert-True ($ingest.csl.Contains(".ingest inline into table PerformanceRuns with (format='multijson')") -and
        $ingest.csl.Contains('"Envelope":')) 'complete envelope in one ingest row'
    $script:remoteRuns = @($baseline, $baseline)
    Assert-True ((Save-KustoPerformanceRun $baseline $config $transport) -eq 'Replay') 'remote duplicate replay deduplicated'
    $script:remoteRuns = @($baseline, $conflict)
    Assert-Throws { Get-KustoPerformanceRuns -Configuration $config -RunId 'offline-baseline' -Transport $transport } 'remote conflicting replay'
    $script:remoteRuns = @()
    $null = Get-KustoPerformanceRuns -Configuration $config -RunId "x'; drop table secret" -Transport $transport
    $query = $script:requests[-1].Body | ConvertFrom-Json -AsHashtable
    $properties = $query.properties | ConvertFrom-Json -AsHashtable
    Assert-True (-not $query.csl.Contains('drop table') -and
        $properties.Parameters.run -ceq "x'; drop table secret") 'query values parameterized'
    $null = Get-KustoPerformanceRuns -Configuration $config -Candidate $candidate -Transport $transport
    $query = $script:requests[-1].Body | ConvertFrom-Json -AsHashtable
    Assert-True ($query.csl.Contains('declare query_parameters(profile:string, before:datetime, candidate:string)')) 'compatible prior query typed parameters'
    Assert-Throws { Get-KustoPerformanceRuns -Configuration $config -RunId 'x' -Transport { throw 'HTTP 403' } } 'transport errors propagate'
    Assert-Throws { Get-KustoPerformanceRuns -Configuration $config -RunId 'x' -Transport { @{ error = 'backend' } } } 'backend error payload'
    Assert-Throws { Get-KustoPerformanceRuns -Configuration $config -RunId 'x' -Transport { @{ Tables = @() } } } 'malformed query shape'
    $script:remoteRuns = @($baseline)
    Assert-Throws { Get-KustoPerformanceRuns -Configuration $config -RunId 'different-run' -Transport $transport } 'out-of-scope backend result rejected'
    $script:remoteRuns = @()
    Assert-Throws { Get-KustoPerformanceRuns -Configuration $config -RunId 'x' -Transport {
        @{ Tables = @(
            @{ TableName = 'Table_0'; Columns = @(@{ ColumnName = 'Envelope' }); Rows = @() },
            @{ TableName = 'QueryStatus'; Columns = @(@{ ColumnName = 'Severity' }); Rows = ,@(2) }
        ) }
    } } 'HTTP200 partial query failure'
    Assert-Throws { Save-KustoPerformanceRun $baseline $config {
        param($request)
        if ($request.Uri.EndsWith('/v1/rest/query')) {
            return @{ Tables = @(@{ TableName = 'Table_0'; Columns = @(@{ ColumnName = 'Envelope' }); Rows = @() }) }
        }
        return @{ Tables = @(@{ Columns = @(@{ ColumnName = 'ExtentId' }); Rows = ,@('00000000-0000-0000-0000-000000000000') }) }
    } } 'zero extent is not ingestion success'
    $unsafe = Copy-Json $config
    $unsafe.Table = 'Runs | take 1'
    $unsafePath = Write-Json 'unsafe-config.json' $unsafe
    Assert-Throws { Read-KustoConfiguration $unsafePath } 'table injection rejected'
    $unsafe.Table = 'Runs'
    $unsafe.Endpoint = 'https://example.invalid/path'
    $unsafePath = Write-Json 'unsafe-config.json' $unsafe
    Assert-Throws { Read-KustoConfiguration $unsafePath } 'endpoint paths rejected'
}
finally { [Environment]::SetEnvironmentVariable('IDWEB_PERF_TEST_TOKEN', $savedToken) }
Write-Output "PASS $script:passed performance-result assertions; all transport tests were offline."
