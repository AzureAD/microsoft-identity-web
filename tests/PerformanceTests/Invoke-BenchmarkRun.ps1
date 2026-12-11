#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Offline', 'RequiresLab')][string]$Category,
    [Parameter(Mandatory)][string]$ArtifactsDirectory,
    [string]$Executable = 'dotnet',
    [Parameter(Mandatory)][string[]]$RunnerArguments,
    [ValidateRange(1, 1200)][int]$TimeoutSeconds = 1200
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$ArtifactsDirectory = [IO.Path]::GetFullPath($ArtifactsDirectory)
$null = New-Item -ItemType Directory -Path $ArtifactsDirectory -Force
# Only reports from this checked execution may enter the aggregate.
Get-ChildItem -LiteralPath $ArtifactsDirectory -Filter '*-report-*' -Recurse -File |
    Remove-Item -Force
$aggregate = Join-Path $ArtifactsDirectory 'aggregate.json'
Remove-Item -LiteralPath $aggregate -Force -ErrorAction SilentlyContinue
$start = [Diagnostics.ProcessStartInfo]::new($Executable)
$start.UseShellExecute = $false
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
foreach ($argument in ($RunnerArguments + @('--anyCategories', $Category, '--filter', '*',
    '--exporters', 'json', '--artifacts', $ArtifactsDirectory))) {
    $start.ArgumentList.Add($argument)
}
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
    Set-Content -LiteralPath (Join-Path $ArtifactsDirectory 'runner.stdout.log') -Value $stdout.GetAwaiter().GetResult() -Encoding utf8NoBOM
    Set-Content -LiteralPath (Join-Path $ArtifactsDirectory 'runner.stderr.log') -Value $stderr.GetAwaiter().GetResult() -Encoding utf8NoBOM
    if ($timedOut) { throw 'Benchmark runner timed out.' }
    if ($process.ExitCode -ne 0) { throw "Benchmark runner failed with exit code $($process.ExitCode)." }
    & (Join-Path $PSScriptRoot 'Merge-BenchmarkReports.ps1') -ReportsDirectory $ArtifactsDirectory -OutputPath $aggregate
}
finally {
    if ($started -and -not $process.HasExited) { $process.Kill($true); $process.WaitForExit() }
    $process.Dispose()
}
