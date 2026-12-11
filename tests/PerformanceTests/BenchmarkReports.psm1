#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function ConvertTo-PublicBenchmarkReport {
    param([Parameter(Mandatory)][object[]]$Reports)

    $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $benchmarks = foreach ($report in $Reports) {
        if (-not $report.Contains('Benchmarks') -or @($report.Benchmarks).Count -eq 0) {
            throw 'Every report must contain benchmarks.'
        }
        foreach ($benchmark in $report.Benchmarks) {
            $name = $benchmark.FullName
            if ($name -isnot [string] -or [string]::IsNullOrWhiteSpace($name) -or
                $name.Length -gt 1024 -or $name -match '[\x00-\x1f<>]' -or $name.Contains('://')) {
                throw 'Benchmark names and parameters must be bounded, public-safe text.'
            }
            if (-not $names.Add($name)) {
                throw "Duplicate benchmark identity '$name'. Use one job per environment."
            }
            $stats = $benchmark.Statistics
            if ($null -eq $stats) { throw "Missing statistics for '$name'." }
            foreach ($key in @('Mean', 'StandardDeviation', 'N')) {
                $value = $stats[$key]
                if ($null -eq $value -or $value -is [string] -or $value -is [bool] -or
                    -not [double]::IsFinite([double]$value)) { throw "Invalid $key for '$name'." }
            }
            if ($stats.Mean -le 0 -or $stats.StandardDeviation -lt 0 -or
                $stats.N -le 0 -or [double]$stats.N -ne [Math]::Floor([double]$stats.N)) {
                throw "Invalid measurements for '$name'."
            }
            [ordered]@{
                FullName = $name
                Statistics = [ordered]@{
                    Mean = $stats.Mean
                    StandardDeviation = $stats.StandardDeviation
                    N = $stats.N
                }
            }
        }
    }
    if (@($benchmarks).Count -eq 0) { throw 'No benchmarks found.' }
    return [ordered]@{ Benchmarks = @($benchmarks | Sort-Object -Property FullName -CaseSensitive) }
}

function Invoke-BenchmarkGit {
    param([Parameter(Mandatory)][string[]]$Arguments)
    $output = & git @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "Git operation '$($Arguments[0])' failed (exit $LASTEXITCODE). $($output -join "`n")"
    }
    return $output
}

Export-ModuleMember -Function ConvertTo-PublicBenchmarkReport, Invoke-BenchmarkGit
