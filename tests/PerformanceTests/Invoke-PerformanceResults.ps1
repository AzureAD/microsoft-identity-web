#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Normalize', 'Store', 'Retrieve', 'Compare')][string]$Command,
    [string]$ReportPath,
    [string]$ManifestPath,
    [string]$InputPath,
    [string]$OutputPath,
    [string]$StoreDirectory,
    [string]$RunId,
    [ValidateSet('Local', 'Kusto')][string]$Backend = 'Local',
    [switch]$EnableRemote,
    [string]$ConfigurationPath,
    [double]$ThresholdPercent = 10,
    [switch]$ReportOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'PerformanceResults.psm1') -Force
$exitCode = 0
try {
    if ($Backend -eq 'Kusto') {
        if (-not $EnableRemote) { throw 'Kusto requires explicit -EnableRemote.' }
        $config = Read-KustoConfiguration $ConfigurationPath
    }
    elseif ($EnableRemote -or $ConfigurationPath) { throw 'Remote options require -Backend Kusto.' }
    if ($Command -eq 'Normalize') {
        $result = ConvertTo-PerformanceRun $ReportPath $ManifestPath
    }
    elseif ($Command -eq 'Store') {
        $run = Read-ResultJson $InputPath
        $status = if ($Backend -eq 'Kusto') { Save-KustoPerformanceRun $run $config } else {
            if (-not $StoreDirectory) { throw 'StoreDirectory is required.' }
            Save-LocalPerformanceRun $run $StoreDirectory
        }
        $result = @{ Status = $status; RunId = $run.Payload.Provenance.RunId }
    }
    elseif ($Command -eq 'Retrieve') {
        if (-not $RunId) { throw 'RunId is required.' }
        $runs = if ($Backend -eq 'Kusto') { @(Get-KustoPerformanceRuns -Configuration $config -RunId $RunId) } else {
            if (-not $StoreDirectory) { throw 'StoreDirectory is required.' }
            @(Get-LocalPerformanceRuns $StoreDirectory)
        }
        $matched = @($runs | Where-Object { $_.Payload.Provenance.RunId -ceq $RunId })
        if ($matched.Count -eq 0) { $result = @{ Status = 'Unavailable'; RunId = $RunId }; $exitCode = 3 }
        else { $result = $matched[0] }
    }
    else {
        $candidate = Read-ResultJson $InputPath
        Assert-PerformanceRun $candidate
        $runs = if ($Backend -eq 'Kusto') { @(Get-KustoPerformanceRuns -Configuration $config -Candidate $candidate) } else {
            if (-not $StoreDirectory) { throw 'StoreDirectory is required.' }
            @(Get-LocalPerformanceRuns $StoreDirectory)
        }
        $result = Compare-PerformanceRuns $candidate $runs $ThresholdPercent
        if ($result.Status -eq 'Unavailable') { $exitCode = 3 }
        elseif ($result.Status -eq 'Regression' -and -not $ReportOnly) { $exitCode = 2 }
    }
    $json = Get-CanonicalJson $result
    if ($OutputPath) { Set-Content -LiteralPath $OutputPath -Value $json -Encoding utf8NoBOM }
    Write-Output $json
}
catch {
    Write-Output (Get-CanonicalJson @{ Status = 'Error'; Message = $_.Exception.Message })
    exit 1
}
exit $exitCode
