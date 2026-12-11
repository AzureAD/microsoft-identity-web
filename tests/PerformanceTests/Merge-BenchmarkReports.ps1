#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ReportsDirectory,
    [Parameter(Mandatory)][string]$OutputPath
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'BenchmarkReports.psm1') -Force
$files = @(Get-ChildItem -LiteralPath $ReportsDirectory -Recurse -File -Filter '*-report-full-compressed.json' |
    Sort-Object -Property FullName)
if ($files.Count -eq 0) { throw 'No full compressed BenchmarkDotNet JSON reports found.' }
$reports = @($files | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json -AsHashtable })
$aggregate = ConvertTo-PublicBenchmarkReport -Reports $reports
$aggregate | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $OutputPath -Encoding utf8NoBOM
Write-Output "Aggregated $($aggregate.Benchmarks.Count) cases from $($files.Count) reports."
