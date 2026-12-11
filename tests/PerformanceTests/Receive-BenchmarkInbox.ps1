#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Prepare', 'Complete')][string]$Command,
    [Parameter(Mandatory)][ValidateSet('Offline', 'RequiresLab')][string]$Category,
    [Parameter(Mandatory)][string]$PagesDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$PublisherRef = 'refs/heads/master'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'BenchmarkReports.psm1') -Force
$PagesDirectory = [IO.Path]::GetFullPath($PagesDirectory)
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$stateFile = Join-Path $OutputDirectory 'publication.json'
if ($PublisherRef -notmatch '^refs/heads/[A-Za-z0-9._/-]+$') { throw 'Invalid publisher branch.' }

function Read-BenchmarkHistory {
    param([string]$DataPath, [string]$Suite)
    $path = Join-Path $PagesDirectory "$DataPath/data.js"
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $text = Get-Content -LiteralPath $path -Raw
    $prefix = 'window.BENCHMARK_DATA = '
    if (-not $text.StartsWith($prefix, [StringComparison]::Ordinal)) { throw 'Invalid benchmark history prefix.' }
    $data = $text.Substring($prefix.Length) | ConvertFrom-Json -AsHashtable
    if (-not $data.Contains('entries') -or $data.entries -isnot [System.Collections.IDictionary]) {
        throw 'Invalid benchmark history; refusing to replace it.'
    }
    if (-not $data.entries.Contains($Suite)) { return @() }
    return @($data.entries[$Suite])
}

if ($Command -eq 'Prepare') {
    $null = New-Item -ItemType Directory -Path $OutputDirectory -Force
    $inbox = Join-Path $PagesDirectory "benchmarks/inbox/$Category"
    $files = @(if (Test-Path -LiteralPath $inbox) {
        Get-ChildItem -LiteralPath $inbox -File -Filter '*.json' | Sort-Object -Property Name
    })
    if ($PublisherRef -cne 'refs/heads/master') {
        $files = @($files | Where-Object {
            if ($_.Length -gt 1MB -or $_.LinkType) { throw 'Invalid inbox file.' }
            $candidate = Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json -AsHashtable
            $candidate.SourceBranch -ceq $PublisherRef -and $candidate.Reason -ceq 'Manual'
        })
    }
    if ($files.Count -eq 0) {
        if ($env:GITHUB_OUTPUT) { Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value 'ready=false' }
        Write-Output "No pending $Category runs."
        return
    }
    $file = $files[0]
    if ($file.Length -gt 1MB -or $file.LinkType) { throw 'Invalid inbox file.' }
    $item = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json -AsHashtable
    $keys = @('SchemaVersion', 'Repository', 'DefinitionId', 'RunId', 'Category', 'Profile',
        'SourceSha', 'SourceBranch', 'Reason', 'CollectedUtc', 'Report')
    if (@($item.Keys).Count -ne $keys.Count -or @($keys | Where-Object { -not $item.Contains($_) }).Count) {
        throw 'Unexpected inbox schema.'
    }
    if ($item.SchemaVersion -ne 1 -or $item.Repository -cne 'AzureAD/microsoft-identity-web' -or
        $item.DefinitionId -ne 3100 -or $item.RunId -notmatch '^[0-9]+-[0-9]+$' -or
        $file.Name -cne "$($item.RunId).json" -or $item.Category -cne $Category -or
        $item.Profile -cne 'windows2022-net8' -or $item.SourceSha -cnotmatch '^[0-9a-f]{40}$' -or
        $item.SourceBranch -notmatch '^refs/heads/[A-Za-z0-9._/-]+$' -or
        $item.Reason -notin @('Manual', 'IndividualCI', 'BatchedCI', 'Schedule')) {
        throw 'Invalid producer provenance.'
    }
    $collected = [DateTimeOffset]::Parse($item.CollectedUtc, [Globalization.CultureInfo]::InvariantCulture)
    if ($collected -gt [DateTimeOffset]::UtcNow.AddMinutes(5) -or $collected.Year -lt 2020) {
        throw 'Invalid collection timestamp.'
    }
    $null = Invoke-BenchmarkGit @('cat-file', '-e', "$($item.SourceSha)^{commit}")
    $mainline = $item.SourceBranch -ceq 'refs/heads/master' -and $item.Reason -cne 'Manual'
    if ($mainline) {
        if ($PublisherRef -cne 'refs/heads/master') { throw 'A branch publisher cannot write master history.' }
        $null = Invoke-BenchmarkGit @('merge-base', '--is-ancestor', $item.SourceSha, 'origin/master')
        $dataPath = "benchmarks/master/$($Category.ToLowerInvariant())"
    }
    else {
        if ($item.Reason -cne 'Manual') { throw 'Only manual runs may use lab history.' }
        $dataPath = "benchmarks/lab/$($item.SourceSha)/$($Category.ToLowerInvariant())"
    }
    $report = ConvertTo-PublicBenchmarkReport @($item.Report)
    $suite = "$Category-windows2022-net8"
    $history = @(Read-BenchmarkHistory -DataPath $dataPath -Suite $suite)
    $report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'aggregate.json') -Encoding utf8NoBOM
    [ordered]@{
        InboxPath = "benchmarks/inbox/$Category/$($file.Name)"
        InboxHash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        SourceSha = $item.SourceSha
        DataPath = $dataPath
        Suite = $suite
        PreviousCount = $history.Count
    } | ConvertTo-Json | Set-Content -LiteralPath $stateFile -Encoding utf8NoBOM
    if ($env:GITHUB_OUTPUT) {
        @('ready=true', "source-sha=$($item.SourceSha)", "data-path=$dataPath",
            "suite=$suite") | Add-Content -LiteralPath $env:GITHUB_OUTPUT
    }
    Write-Output "Prepared $Category $($item.RunId), source $($item.SourceSha), destination $dataPath."
    return
}

$state = Get-Content -LiteralPath $stateFile -Raw | ConvertFrom-Json -AsHashtable
$report = Get-Content -LiteralPath (Join-Path $OutputDirectory 'aggregate.json') -Raw | ConvertFrom-Json -AsHashtable
for ($attempt = 1; $attempt -le 3; $attempt++) {
    $null = Invoke-BenchmarkGit @('-C', $PagesDirectory, 'fetch', 'origin', 'gh-pages')
    $null = Invoke-BenchmarkGit @('-C', $PagesDirectory, 'reset', '--hard', 'FETCH_HEAD')
    $history = @(Read-BenchmarkHistory -DataPath $state.DataPath -Suite $state.Suite)
    if ($history.Count -le $state.PreviousCount) { throw 'The benchmark action did not publish data; retaining inbox.' }
    $last = $history[-1]
    if ($last.commit.id -cne $state.SourceSha -or $last.tool -cne 'benchmarkdotnet' -or
        @($last.benches).Count -ne $report.Benchmarks.Count) { throw 'Published benchmark provenance mismatch.' }
    for ($i = 0; $i -lt $report.Benchmarks.Count; $i++) {
        if ($last.benches[$i].name -cne $report.Benchmarks[$i].FullName -or
            $last.benches[$i].unit -cne 'ns' -or
            $last.benches[$i].value -ne $report.Benchmarks[$i].Statistics.Mean) {
            throw 'Published benchmark measurements mismatch.'
        }
    }
    $inboxFile = Join-Path $PagesDirectory $state.InboxPath
    if ((Get-FileHash -LiteralPath $inboxFile -Algorithm SHA256).Hash -cne $state.InboxHash) {
        throw 'Inbox changed while publishing.'
    }
    # Keep public-safe provenance alongside the action-managed history.
    $receipt = Join-Path $PagesDirectory "benchmarks/published/$Category"
    $null = New-Item -ItemType Directory -Path $receipt -Force
    Move-Item -LiteralPath $inboxFile -Destination (Join-Path $receipt ([IO.Path]::GetFileName($inboxFile)))
    $null = Invoke-BenchmarkGit @('-C', $PagesDirectory, 'add', '--', $state.InboxPath, "benchmarks/published/$Category")
    $null = Invoke-BenchmarkGit @('-C', $PagesDirectory, '-c', 'user.name=github-actions[bot]',
        '-c', 'user.email=41898282+github-actions[bot]@users.noreply.github.com', 'commit', '-m',
        "Published $Category benchmark $($state.SourceSha)")
    & git -C $PagesDirectory push origin HEAD:refs/heads/gh-pages
    if ($LASTEXITCODE -eq 0) { return }
    if ($attempt -eq 3) { throw 'Could not acknowledge published benchmark; inbox is retained remotely.' }
}
