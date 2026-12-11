#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

param(
    [string]$BenchmarkAssembly = (Join-Path $PSScriptRoot '..\..\benchmark\bin\Release\net8.0\Benchmarks.dll'),
    [string]$ArtifactsDirectory = (Join-Path $PSScriptRoot '..\..\artifacts\benchmark-exit-code-tests')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$assemblyPath = (Resolve-Path -LiteralPath $BenchmarkAssembly).Path
$assemblyDirectory = Split-Path -Parent $assemblyPath
New-Item -ItemType Directory -Path $ArtifactsDirectory -Force | Out-Null
$ArtifactsDirectory = (Resolve-Path -LiteralPath $ArtifactsDirectory).Path

function Assert-CommandExitCode {
    param([string]$Name, [string[]]$Arguments, [int]$Expected)

    $stdoutPath = Join-Path $ArtifactsDirectory "$Name.stdout.log"
    $stderrPath = Join-Path $ArtifactsDirectory "$Name.stderr.log"
    $process = Start-Process -FilePath dotnet -ArgumentList (@("`"$assemblyPath`"") + $Arguments) `
        -NoNewWindow -PassThru -RedirectStandardOutput $stdoutPath -RedirectStandardError $stderrPath
    if (-not $process.WaitForExit(60000)) {
        Stop-Process -Id $process.Id
        throw "$Name exceeded 60 seconds."
    }
    if ($process.ExitCode -ne $Expected) {
        throw "$Name returned $($process.ExitCode), expected $Expected. See $stdoutPath and $stderrPath."
    }
    Write-Output "PASS $Name (exit $Expected)"
}

Assert-CommandExitCode -Name 'help' -Arguments @('--help') -Expected 0
Assert-CommandExitCode -Name 'version' -Arguments @('--version') -Expected 0
Assert-CommandExitCode -Name 'uppercase-help' -Arguments @('--HELP') -Expected 0
Assert-CommandExitCode -Name 'uppercase-version' -Arguments @('--VERSION') -Expected 0
Assert-CommandExitCode -Name 'invalid-list-help' -Arguments @('--list', 'invalid', '--help') -Expected 1
Assert-CommandExitCode -Name 'invalid-list-version' -Arguments @('--list', 'invalid', '--version') -Expected 1
Assert-CommandExitCode -Name 'info' -Arguments @('--info') -Expected 0
Assert-CommandExitCode -Name 'list-flat' -Arguments @('--list', 'flat') -Expected 0
Assert-CommandExitCode -Name 'list-tree' -Arguments @('--list', 'tree') -Expected 0
Assert-CommandExitCode -Name 'list-equals' -Arguments @('--list=flat') -Expected 0
Assert-CommandExitCode -Name 'list-offline' -Arguments @('--anyCategories', 'Offline', '--filter', '*', '--list', 'flat') -Expected 0
Assert-CommandExitCode -Name 'list-requires-lab' -Arguments @('--anyCategories', 'RequiresLab', '--filter', '*', '--list', 'flat') -Expected 0
Assert-CommandExitCode -Name 'no-match' -Arguments @('--filter', 'DefinitelyNoSuchBenchmark') -Expected 1
Assert-CommandExitCode -Name 'invalid-option' -Arguments @('--not-a-benchmark-option') -Expected 1
Assert-CommandExitCode -Name 'invalid-list' -Arguments @('--list', 'invalid') -Expected 1
Assert-CommandExitCode -Name 'invalid-job' -Arguments @(
    '--filter', 'Benchmarks.CredentialRecoveryBenchmark.CachedApplicationAfterFallbackAsync',
    '--invocationCount', '1', '--unrollFactor', '3') -Expected 1

function Assert-ResponseExitCode {
    param([string]$Name, [string]$Content, [int]$Expected)

    $responsePath = Join-Path $ArtifactsDirectory "$Name.rsp"
    Set-Content -LiteralPath $responsePath -Value $Content -Encoding utf8NoBOM
    Assert-CommandExitCode -Name $Name -Arguments @("`"@$responsePath`"") -Expected $Expected
}

Assert-ResponseExitCode -Name 'response-help' -Content '--help' -Expected 0
Assert-ResponseExitCode -Name 'response-version' -Content '--version' -Expected 0
Assert-ResponseExitCode -Name 'response-uppercase-help' -Content '--HELP' -Expected 0
Assert-ResponseExitCode -Name 'response-uppercase-version' -Content '--VERSION' -Expected 0
Assert-ResponseExitCode -Name 'response-invalid-help' -Content '--list invalid --help' -Expected 1
Assert-ResponseExitCode -Name 'response-invalid-version' -Content '--list invalid --version' -Expected 1
Assert-ResponseExitCode -Name 'response-list' -Content '--list flat' -Expected 0
# BDN 0.13.12 expands one response-file level, not nested response files.
$responseHelpPath = Join-Path $ArtifactsDirectory 'response-help.rsp'
Assert-ResponseExitCode -Name 'response-nested-help' `
    -Content "@$responseHelpPath`n--filter DefinitelyNoSuchBenchmark" -Expected 1

$listedBenchmarks = Get-Content -LiteralPath (Join-Path $ArtifactsDirectory 'list-flat.stdout.log') -Raw
foreach ($method in @('CreateAuthorizationHeaderAsync', 'GetTokenAcquirerAsync')) {
    if (-not $listedBenchmarks.Contains("Benchmarks.TokenAcquisitionBenchmark.$method")) {
        throw "The pipeline benchmark $method was not discovered."
    }
}
Write-Output 'PASS pipeline benchmark discovery'
$offline = Get-Content -LiteralPath (Join-Path $ArtifactsDirectory 'list-offline.stdout.log') -Raw
$requiresLab = Get-Content -LiteralPath (Join-Path $ArtifactsDirectory 'list-requires-lab.stdout.log') -Raw
if (-not $offline.Contains('CredentialRecoveryBenchmark') -or $offline.Contains('TokenAcquisitionBenchmark') -or
    -not $requiresLab.Contains('TokenAcquisitionBenchmark') -or $requiresLab.Contains('CredentialRecoveryBenchmark')) {
    throw 'Offline and RequiresLab categories must discover disjoint benchmark workloads.'
}
Write-Output 'PASS Offline and RequiresLab category isolation'

$resolver = [System.ResolveEventHandler] {
    param($sender, $eventArgs)
    $path = Join-Path $assemblyDirectory (([Reflection.AssemblyName]$eventArgs.Name).Name + '.dll')
    if (Test-Path -LiteralPath $path) {
        return [Reflection.Assembly]::LoadFrom($path)
    }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)
try {
    $null = [Reflection.Assembly]::LoadFrom((Join-Path $assemblyDirectory 'BenchmarkDotNet.dll'))
    $assembly = [Reflection.Assembly]::LoadFrom($assemblyPath)
    $exitCodeMethod = $assembly.GetType('daemon_console.Program').GetMethod(
        'GetExitCode', [Reflection.BindingFlags]'NonPublic,Static')
    if ($null -eq $exitCodeMethod) {
        throw 'The benchmark executable does not contain execution-result validation.'
    }

    function Assert-RunExitCode {
        param([string]$Name, [object[]]$Summaries, [int]$Expected)

        $arguments = [object[]]::new(1)
        $arguments[0] = [BenchmarkDotNet.Reports.Summary[]]$Summaries
        $actual = $exitCodeMethod.Invoke($null, $arguments)
        if ($actual -ne $Expected) {
            throw "$Name returned $actual, expected $Expected."
        }
        Write-Output "PASS $Name (exit $Expected)"
    }

    function New-TestSummary {
        param($Report, [bool]$CriticalError = $false)

        $errors = [System.Collections.Immutable.ImmutableArray[BenchmarkDotNet.Validators.ValidationError]]::Empty
        if ($CriticalError) {
            $validationError = [BenchmarkDotNet.Validators.ValidationError]::new($true, 'Regression fixture validation failure', $null)
            $errors = [System.Collections.Immutable.ImmutableArray]::Create[BenchmarkDotNet.Validators.ValidationError]($validationError)
        }
        return [BenchmarkDotNet.Reports.Summary]::new(
            'ExitCodeRegression',
            [System.Collections.Immutable.ImmutableArray]::Create[BenchmarkDotNet.Reports.BenchmarkReport]($Report),
            [BenchmarkDotNet.Environments.HostEnvironmentInfo]::GetCurrent(),
            $ArtifactsDirectory, $ArtifactsDirectory, [TimeSpan]::Zero,
            [Globalization.CultureInfo]::InvariantCulture, $errors,
            [System.Collections.Immutable.ImmutableArray[BenchmarkDotNet.Columns.IColumnHidingRule]]::Empty,
            [BenchmarkDotNet.Reports.SummaryStyle]::Default)
    }

    # Arrange a real report with measurements from one launch followed by a failed launch.
    $benchmarkType = $assembly.GetType('Benchmarks.CredentialRecoveryBenchmark')
    $benchmarkCase = [BenchmarkDotNet.Running.BenchmarkConverter]::TypeToBenchmarks(
        $benchmarkType, [BenchmarkDotNet.Configs.DefaultConfig]::Instance).BenchmarksCases[0]
    $successfulLaunch = [BenchmarkDotNet.Toolchains.Results.ExecuteResult]::new(
        $true, 0, 1, [string[]]@('WorkloadResult   1: 1 op, 100.00 ns, 100.0000 ns/op'),
        [string[]]@(), [string[]]@(), 1)
    $failedLaunch = [BenchmarkDotNet.Toolchains.Results.ExecuteResult]::new(
        $true, 1, 2, [string[]]@(), [string[]]@(), [string[]]@(), 2)
    $partialReport = [BenchmarkDotNet.Reports.BenchmarkReport]::new(
        $false, $benchmarkCase, $null, $null,
        [BenchmarkDotNet.Toolchains.Results.ExecuteResult[]]@($successfulLaunch, $failedLaunch), $null)
    if ($partialReport.ResultStatistics.N -ne 1 -or $partialReport.ResultStatistics.Mean -ne 100) {
        throw 'The partial-launch fixture must retain valid measurements.'
    }
    $successfulReport = [BenchmarkDotNet.Reports.BenchmarkReport]::new(
        $true, $benchmarkCase, $null, $null,
        [BenchmarkDotNet.Toolchains.Results.ExecuteResult[]]@($successfulLaunch), $null)

    # Act and assert: retained statistics must not turn a failed run into success.
    $successfulSummary = New-TestSummary -Report $successfulReport
    $partialSummary = New-TestSummary -Report $partialReport
    $invalidSummary = New-TestSummary -Report $successfulReport -CriticalError $true
    Assert-RunExitCode -Name 'successful-report' -Summaries @($successfulSummary) -Expected 0
    Assert-RunExitCode -Name 'partial-launch-failure' -Summaries @($partialSummary) -Expected 1
    Assert-RunExitCode -Name 'mixed-summaries' -Summaries @($successfulSummary, $partialSummary) -Expected 1
    Assert-RunExitCode -Name 'critical-validation-failure' -Summaries @($invalidSummary) -Expected 1
    Assert-RunExitCode -Name 'empty-run' -Summaries @() -Expected 1
}
finally {
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}
