#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProvenancePath,
    [Parameter(Mandatory)][string]$ReportPath,
    [Parameter(Mandatory)][string]$ManifestPath,
    [Parameter(Mandatory)][string]$LogDirectory,
    [string]$Executable = 'dotnet',
    [Parameter(Mandatory)][string[]]$RunnerArguments,
    [ValidateRange(1, 1200)][int]$TimeoutSeconds = 1200
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'PerformanceResults.psm1') -Force
$provenance = Read-ResultJson $ProvenancePath
Assert-Provenance $provenance
# A stale report or manifest must never certify this execution.
foreach ($path in @($ReportPath, $ManifestPath)) {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
}
$null = New-Item -ItemType Directory -Path $LogDirectory -Force
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = $Executable
$start.UseShellExecute = $false
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
foreach ($argument in $RunnerArguments) { $start.ArgumentList.Add($argument) }
$process = [Diagnostics.Process]::new()
$process.StartInfo = $start
$started = $false
try {
    if (-not $process.Start()) { throw 'Runner failed to start.' }
    $started = $true
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $timedOut = -not $process.WaitForExit($TimeoutSeconds * 1000)
    if ($timedOut) {
        $process.Kill($true)
        $process.WaitForExit()
    }
    Set-Content -LiteralPath (Join-Path $LogDirectory 'runner.stdout.log') -Value $stdout.GetAwaiter().GetResult() -Encoding utf8NoBOM
    Set-Content -LiteralPath (Join-Path $LogDirectory 'runner.stderr.log') -Value $stderr.GetAwaiter().GetResult() -Encoding utf8NoBOM
    if ($timedOut) { throw 'Benchmark runner timed out.' }
    if ($process.ExitCode -ne 0) { throw "Benchmark runner failed with exit code $($process.ExitCode)." }
    $manifest = [ordered]@{
        SchemaVersion = 1
        Provenance = $provenance
        Runner = @{ Completed = $true; ExitCode = $process.ExitCode; Tool = 'checked-process-exit' }
        ReportSha256 = (Get-FileHash -LiteralPath $ReportPath -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    Set-Content -LiteralPath $ManifestPath -Value (Get-CanonicalJson $manifest) -Encoding utf8NoBOM
    try { $null = ConvertTo-PerformanceRun $ReportPath $ManifestPath }
    catch { Remove-Item -LiteralPath $ManifestPath -Force; throw }
}
finally {
    if ($started -and -not $process.HasExited) { $process.Kill($true); $process.WaitForExit() }
    $process.Dispose()
}
