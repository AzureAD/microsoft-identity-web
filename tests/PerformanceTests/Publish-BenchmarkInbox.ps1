#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Offline', 'RequiresLab')][string]$Category,
    [Parameter(Mandatory)][string]$AggregatePath,
    [Parameter(Mandatory)][string]$WorktreePath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'BenchmarkReports.psm1') -Force
if ($env:BUILD_REPOSITORY_URI -notmatch '^https://github\.com/AzureAD/microsoft-identity-web(?:\.git)?$' -or
    $env:SYSTEM_DEFINITIONID -ne '3100' -or $env:BUILD_REASON -eq 'PullRequest' -or
    $env:BUILD_SOURCEVERSION -notmatch '^[0-9a-f]{40}$' -or
    $env:BUILD_BUILDID -notmatch '^[0-9]+$' -or $env:SYSTEM_JOBATTEMPT -notmatch '^[0-9]+$' -or
    $env:BUILD_SOURCEBRANCH -notmatch '^refs/heads/[A-Za-z0-9._/-]+$') {
    throw 'Only the existing repository performance pipeline may submit benchmark results.'
}
if ($env:BUILD_SOURCEBRANCH -ne 'refs/heads/master' -and $env:BUILD_REASON -ne 'Manual') {
    throw 'Non-master benchmark runs must be manually queued.'
}
$head = (Invoke-BenchmarkGit @('rev-parse', 'HEAD')).Trim()
if ($head -ne $env:BUILD_SOURCEVERSION) { throw 'Source SHA does not match the benchmark checkout.' }
$remote = (Invoke-BenchmarkGit @('remote', 'get-url', 'origin')).Trim()
if ($remote -notmatch '^https://github\.com/AzureAD/microsoft-identity-web(?:\.git)?$') {
    throw 'Unexpected checkout remote; refusing credential forwarding.'
}
$report = ConvertTo-PublicBenchmarkReport @((Get-Content -LiteralPath $AggregatePath -Raw | ConvertFrom-Json -AsHashtable))
$runId = "$env:BUILD_BUILDID-$env:SYSTEM_JOBATTEMPT"
$payload = [ordered]@{
    SchemaVersion = 1
    Repository = 'AzureAD/microsoft-identity-web'
    DefinitionId = 3100
    RunId = $runId
    Category = $Category
    Profile = 'windows2022-net8'
    SourceSha = $head
    SourceBranch = $env:BUILD_SOURCEBRANCH
    Reason = $env:BUILD_REASON
    CollectedUtc = [DateTimeOffset]::UtcNow.ToString('o')
    Report = $report
} | ConvertTo-Json -Depth 15
$WorktreePath = [IO.Path]::GetFullPath($WorktreePath)
if (Test-Path -LiteralPath $WorktreePath) { throw 'Inbox worktree path must not already exist.' }
# Git worktrees share the checkout's existing HTTP credentials. Never extract a token.
$null = Invoke-BenchmarkGit @('fetch', 'origin', 'gh-pages')
$null = Invoke-BenchmarkGit @('worktree', 'add', '--detach', $WorktreePath, 'FETCH_HEAD')
try {
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        $directory = Join-Path $WorktreePath "benchmarks/inbox/$Category"
        $null = New-Item -ItemType Directory -Path $directory -Force
        $file = Join-Path $directory "$runId.json"
        if (Test-Path -LiteralPath $file) { throw 'This run already exists in the inbox; do not overwrite it.' }
        Set-Content -LiteralPath $file -Value $payload -Encoding utf8NoBOM
        $null = Invoke-BenchmarkGit @('-C', $WorktreePath, 'add', '--', "benchmarks/inbox/$Category/$runId.json")
        $null = Invoke-BenchmarkGit @('-C', $WorktreePath, '-c', 'user.name=benchmark-producer',
            '-c', 'user.email=benchmark-producer@users.noreply.github.com', 'commit', '-m', "Queue $Category benchmark $runId")
        & git -C $WorktreePath push origin HEAD:refs/heads/gh-pages
        if ($LASTEXITCODE -eq 0) {
            Write-Output "Queued $Category benchmark $runId using existing checkout authentication."
            return
        }
        if ($attempt -eq 3) {
            throw 'ADO checkout identity could not push the gh-pages inbox. No alternative credentials or offline-only fallback is permitted.'
        }
        $null = Invoke-BenchmarkGit @('-C', $WorktreePath, 'fetch', 'origin', 'gh-pages')
        $null = Invoke-BenchmarkGit @('-C', $WorktreePath, 'reset', '--hard', 'FETCH_HEAD')
    }
}
finally {
    $null = Invoke-BenchmarkGit @('worktree', 'remove', '--force', $WorktreePath)
}
