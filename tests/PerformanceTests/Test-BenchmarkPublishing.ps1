#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

param([string]$ArtifactsDirectory = (Join-Path $PSScriptRoot '..\..\artifacts\benchmark-publishing-tests'))
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'BenchmarkReports.psm1') -Force
$null = New-Item -ItemType Directory -Path $ArtifactsDirectory -Force
$ArtifactsDirectory = [IO.Path]::GetFullPath($ArtifactsDirectory)
$reports = Join-Path $ArtifactsDirectory 'reports'
if (Test-Path -LiteralPath $reports) { Remove-Item -LiteralPath $reports -Recurse -Force }
$null = New-Item -ItemType Directory -Path (Join-Path $reports 'nested') -Force
$fixture = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Fixtures\token-acquisition.bdn.json') -Raw
Set-Content -LiteralPath (Join-Path $reports 'original-report-full-compressed.json') -Value $fixture
@{
    Benchmarks = @(
        @{ FullName = 'Examples.NewClass.NewMethod(Size: 1)'; Statistics = @{ N = 2; Mean = 10; StandardDeviation = 1 } },
        @{ FullName = 'Examples.NewClass.NewMethod(Size: 20)'; Statistics = @{ N = 2; Mean = 20; StandardDeviation = 2 } }
    )
    HostEnvironmentInfo = @{ Machine = 'must-not-be-published' }
} | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $reports 'nested\new-report-full-compressed.json')
$output = Join-Path $ArtifactsDirectory 'aggregate.json'
& (Join-Path $PSScriptRoot 'Merge-BenchmarkReports.ps1') -ReportsDirectory $reports -OutputPath $output
$aggregate = Get-Content -LiteralPath $output -Raw | ConvertFrom-Json -AsHashtable
if ($aggregate.Benchmarks.Count -ne 4 -or $aggregate.Contains('HostEnvironmentInfo') -or
    @($aggregate.Benchmarks | Where-Object { $_.Contains('Memory') }).Count) {
    throw 'Generic aggregation or public-field allowlist failed.'
}
Write-Output 'PASS multiple reports, new classes/methods, parameter cases and sanitization'

function Assert-Rejected {
    param([string]$Name, [scriptblock]$Operation)
    $rejected = $false
    try { & $Operation | Out-Null } catch { $rejected = $true }
    if (-not $rejected) { throw "$Name unexpectedly succeeded." }
    Write-Output "PASS $Name rejected"
}
Assert-Rejected 'duplicate identity across reports' {
    ConvertTo-PublicBenchmarkReport @($aggregate, $aggregate)
}
foreach ($key in @('Mean', 'StandardDeviation', 'N')) {
    $bad = $fixture | ConvertFrom-Json -AsHashtable
    $bad.Benchmarks[0].Statistics[$key] = -1
    Assert-Rejected "invalid $key" { ConvertTo-PublicBenchmarkReport @($bad) }
}
$bad = $fixture | ConvertFrom-Json -AsHashtable
$bad.Benchmarks[0].Statistics = $null
Assert-Rejected 'missing statistics in partial report' { ConvertTo-PublicBenchmarkReport @($bad) }
$bad = $fixture | ConvertFrom-Json -AsHashtable
$bad.Benchmarks[0].FullName = 'Examples.Method(value: https://private.example)'
Assert-Rejected 'nonpublic parameter URL' { ConvertTo-PublicBenchmarkReport @($bad) }
Assert-Rejected 'empty report' { ConvertTo-PublicBenchmarkReport @(@{ Benchmarks = @() }) }

$runner = Join-Path $ArtifactsDirectory 'runner.cjs'
@'
const fs = require('node:fs');
const path = require('node:path');
const args = process.argv.slice(2);
if (args[args.indexOf('--anyCategories') + 1] !== 'Offline') process.exit(9);
const output = args[args.indexOf('--artifacts') + 1];
fs.mkdirSync(path.join(output, 'results'), {recursive:true});
fs.copyFileSync(process.env.BENCHMARK_TEST_FIXTURE, path.join(output, 'results', 'test-report-full-compressed.json'));
console.log('fixture runner, not a measured benchmark');
process.exit(Number(process.env.BENCHMARK_TEST_EXIT));
'@ | Set-Content -LiteralPath $runner
$savedFixture = $env:BENCHMARK_TEST_FIXTURE
$savedExit = $env:BENCHMARK_TEST_EXIT
try {
    $env:BENCHMARK_TEST_FIXTURE = Join-Path $PSScriptRoot 'Fixtures\token-acquisition.bdn.json'
    $env:BENCHMARK_TEST_EXIT = '0'
    $runDirectory = Join-Path $ArtifactsDirectory 'runner-output'
    & (Join-Path $PSScriptRoot 'Invoke-BenchmarkRun.ps1') -Category Offline -ArtifactsDirectory $runDirectory `
        -Executable node -RunnerArguments @($runner) -TimeoutSeconds 10
    if (-not (Test-Path -LiteralPath (Join-Path $runDirectory 'aggregate.json'))) { throw 'Successful runner did not aggregate.' }
    $env:BENCHMARK_TEST_EXIT = '7'
    Assert-Rejected 'nonzero runner with valid retained measurements' {
        & (Join-Path $PSScriptRoot 'Invoke-BenchmarkRun.ps1') -Category Offline -ArtifactsDirectory $runDirectory `
            -Executable node -RunnerArguments @($runner) -TimeoutSeconds 10
    }
    if (Test-Path -LiteralPath (Join-Path $runDirectory 'aggregate.json')) { throw 'Stale aggregate survived a failed run.' }
    if (-not (Test-Path -LiteralPath (Join-Path $runDirectory 'runner.stdout.log'))) { throw 'Runner log missing.' }
    Write-Output 'PASS stale aggregate removed and raw reports/logs retained after failure'
}
finally {
    $env:BENCHMARK_TEST_FIXTURE = $savedFixture
    $env:BENCHMARK_TEST_EXIT = $savedExit
    Remove-Item -LiteralPath $runner -Force
}
