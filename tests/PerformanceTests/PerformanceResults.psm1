#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-CanonicalJson {
    param($Value)
    if ($null -eq $Value) { return 'null' }
    if ($Value -is [System.Collections.IDictionary]) {
        $keys = [string[]]@($Value.Keys)
        [array]::Sort($keys, [StringComparer]::Ordinal)
        $parts = foreach ($key in $keys) {
            (ConvertTo-Json -InputObject ([string]$key) -Compress) + ':' + (Get-CanonicalJson $Value[$key])
        }
        return '{' + ($parts -join ',') + '}'
    }
    if ($Value -is [array]) {
        $parts = foreach ($item in $Value) { Get-CanonicalJson $item }
        return '[' + ($parts -join ',') + ']'
    }
    if (($Value -is [double] -or $Value -is [float]) -and [double]::IsFinite([double]$Value)) {
        if ($Value -eq 0) { return '0' }
        return ([double]$Value).ToString('R', [Globalization.CultureInfo]::InvariantCulture)
    }
    return ConvertTo-Json -InputObject $Value -Depth 50 -Compress
}

function Get-ResultHash {
    param($Value)
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
        [Text.Encoding]::UTF8.GetBytes((Get-CanonicalJson $Value)))).ToLowerInvariant()
}

function Read-ResultJson {
    param([string]$Path)
    return ConvertFrom-ResultJson (Get-Content -LiteralPath $Path -Raw)
}

function ConvertFrom-ResultJson {
    param([string]$Json)
    function Convert-Element {
        param([System.Text.Json.JsonElement]$Element)
        switch ($Element.ValueKind) {
            'Object' {
                $map = [ordered]@{}
                foreach ($property in $Element.EnumerateObject()) {
                    if ($map.Contains($property.Name)) { throw 'Duplicate JSON property.' }
                    $map[$property.Name] = Convert-Element $property.Value
                }
                return $map
            }
            'Array' {
                $items = @(foreach ($item in $Element.EnumerateArray()) { Convert-Element $item })
                return ,$items
            }
            'String' { return $Element.GetString() }
            'Number' {
                $integer = 0L
                if ($Element.TryGetInt64([ref]$integer)) { return $integer }
                return $Element.GetDouble()
            }
            'True' { return $true }
            'False' { return $false }
            'Null' { return $null }
            default { throw 'Unsupported JSON value.' }
        }
    }
    $document = [System.Text.Json.JsonDocument]::Parse($Json)
    try { return Convert-Element $document.RootElement }
    finally { $document.Dispose() }
}

function Assert-Text {
    param($Value, [string]$Name)
    if ($Value -isnot [string] -or [string]::IsNullOrWhiteSpace($Value) -or $Value.Length -gt 2048) {
        throw "Invalid or missing $Name."
    }
}

function Assert-Number {
    param($Value, [string]$Name, [switch]$Positive)
    if ($null -eq $Value -or $Value -is [string] -or $Value -is [bool] -or
        $Value -isnot [ValueType] -or -not [double]::IsFinite([double]$Value) -or
        [double]$Value -lt 0 -or ($Positive -and [double]$Value -eq 0)) {
        throw "Invalid $Name."
    }
}

function Assert-Hash {
    param($Value)
    if ($Value -isnot [string] -or $Value -cnotmatch '^[a-f0-9]{64}$') { throw 'Invalid SHA-256 hash.' }
}

function Assert-Fields {
    param($Value, [string[]]$Names)
    if ($Value -isnot [System.Collections.IDictionary] -or
        (Compare-Object @($Value.Keys | Sort-Object) @($Names | Sort-Object) -CaseSensitive)) {
        throw "Expected fields: $($Names -join ', ')."
    }
}

function Assert-Provenance {
    param($Value)
    Assert-Fields $Value @('RunId', 'BuildId', 'Commit', 'Branch', 'Timestamp', 'Scenario', 'ExpectedCases')
    foreach ($name in @('RunId', 'BuildId', 'Commit', 'Branch', 'Timestamp', 'Scenario')) {
        Assert-Text $Value[$name] $name
    }
    if ($Value.Commit -cnotmatch '^[a-fA-F0-9]{40}$') { throw 'Commit must be a full Git SHA.' }
    if ($Value.Timestamp -notmatch '^\d{4}-\d\d-\d\dT.*Z$') { throw 'Timestamp must be UTC ISO 8601.' }
    $null = [DateTimeOffset]::Parse($Value.Timestamp, [Globalization.CultureInfo]::InvariantCulture)
    Assert-ExpectedCases $Value.ExpectedCases
}

function Assert-ExpectedCases {
    param($Cases)
    if ($Cases -isnot [array] -or $Cases.Count -eq 0) { throw 'ExpectedCases must be a nonempty array.' }
    foreach ($case in $Cases) { Assert-Text $case 'expected case' }
    if (@($Cases | Sort-Object -Unique -CaseSensitive).Count -ne $Cases.Count) { throw 'Duplicate expected cases.' }
}

function Assert-HostProfile {
    param($HostProfile)
    Assert-Fields $HostProfile @('BenchmarkDotNetVersion', 'OsVersion', 'ProcessorName', 'PhysicalProcessorCount',
        'PhysicalCoreCount', 'LogicalCoreCount', 'RuntimeVersion', 'Architecture', 'Configuration', 'DotNetCliVersion',
        'HasAttachedDebugger', 'HasRyuJit')
    foreach ($field in @('BenchmarkDotNetVersion', 'OsVersion', 'ProcessorName', 'RuntimeVersion',
            'Architecture', 'Configuration', 'DotNetCliVersion')) {
        Assert-Text $HostProfile[$field] $field
    }
    foreach ($field in @('PhysicalProcessorCount', 'PhysicalCoreCount', 'LogicalCoreCount')) {
        Assert-Number $HostProfile[$field] $field -Positive
        if ([math]::Truncate($HostProfile[$field]) -ne $HostProfile[$field]) { throw "Invalid $field." }
    }
    foreach ($field in @('HasAttachedDebugger', 'HasRyuJit')) {
        if ($HostProfile[$field] -isnot [bool]) { throw "Invalid $field." }
    }
}

function ConvertTo-PerformanceRun {
    param([string]$ReportPath, [string]$ManifestPath)
    $manifest = Read-ResultJson $ManifestPath
    Assert-Fields $manifest @('SchemaVersion', 'Provenance', 'Runner', 'ReportSha256')
    Assert-Provenance $manifest.Provenance
    Assert-Fields $manifest.Runner @('Completed', 'ExitCode', 'Tool')
    Assert-Text $manifest.Runner.Tool 'runner tool'
    Assert-Hash $manifest.ReportSha256
    if (($manifest.SchemaVersion -isnot [int] -and $manifest.SchemaVersion -isnot [long]) -or
        $manifest.SchemaVersion -ne 1 -or $manifest.Runner.Completed -isnot [bool] -or
        -not $manifest.Runner.Completed -or
        ($manifest.Runner.ExitCode -isnot [int] -and $manifest.Runner.ExitCode -isnot [long]) -or $manifest.Runner.ExitCode -ne 0 -or
        $manifest.Runner.Tool -cne 'checked-process-exit') {
        throw 'A checked successful runner manifest is required; statistics are not success evidence.'
    }
    $sourceHash = (Get-FileHash -LiteralPath $ReportPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($sourceHash -cne $manifest.ReportSha256) { throw 'Report does not match runner evidence.' }
    $report = Read-ResultJson $ReportPath
    if (-not $report.Contains('Benchmarks') -or $report.Benchmarks -isnot [array] -or $report.Benchmarks.Count -eq 0) {
        throw 'No benchmarks in report.'
    }
    $hostProfile = [ordered]@{}
    foreach ($field in @('BenchmarkDotNetVersion', 'OsVersion', 'ProcessorName', 'PhysicalProcessorCount',
            'PhysicalCoreCount', 'LogicalCoreCount', 'RuntimeVersion', 'Architecture', 'Configuration', 'DotNetCliVersion',
            'HasAttachedDebugger', 'HasRyuJit')) {
        if (-not $report.HostEnvironmentInfo.Contains($field) -or $null -eq $report.HostEnvironmentInfo[$field]) {
            throw "Missing host profile field $field."
        }
        $hostProfile[$field] = $report.HostEnvironmentInfo[$field]
    }
    Assert-HostProfile $hostProfile
    $cases = foreach ($benchmark in $report.Benchmarks) {
        foreach ($field in @('FullName', 'DisplayInfo')) { Assert-Text $benchmark[$field] $field }
        if (-not $benchmark.Contains('Parameters') -or $benchmark.Parameters -isnot [string]) { throw 'Missing parameters.' }
        if ($benchmark.DisplayInfo -notmatch '^.+?: (.+)$') { throw 'Missing benchmark job descriptor.' }
        $job = $Matches[1]
        $identity = [ordered]@{ FullName = $benchmark.FullName; Parameters = $benchmark.Parameters; Job = $job }
        $statistics = $benchmark.Statistics
        Assert-Number $statistics.N 'sample count' -Positive
        if ([math]::Truncate($statistics.N) -ne $statistics.N) { throw 'Sample count must be integral.' }
        Assert-Number $statistics.Mean 'mean ns' -Positive
        Assert-Number $statistics.StandardDeviation 'standard deviation ns'
        if ($statistics.OriginalValues -isnot [array] -or $statistics.OriginalValues.Count -ne $statistics.N) {
            throw 'Sample count does not match original values.'
        }
        foreach ($sample in $statistics.OriginalValues) { Assert-Number $sample 'sample ns' -Positive }
        $allocated = $null
        if ($benchmark.Contains('Memory') -and $null -ne $benchmark.Memory -and
            $benchmark.Memory.Contains('BytesAllocatedPerOperation') -and $null -ne $benchmark.Memory.BytesAllocatedPerOperation) {
            Assert-Number $benchmark.Memory.BytesAllocatedPerOperation 'allocated bytes/op'
            $allocated = $benchmark.Memory.BytesAllocatedPerOperation
        }
        [ordered]@{
            CaseId = Get-ResultHash $identity
            Identity = $identity
            Samples = $statistics.N
            Mean = $statistics.Mean
            StandardDeviation = $statistics.StandardDeviation
            TimeUnit = 'ns'
            AllocatedBytes = $allocated
            AllocationUnit = 'bytes/op'
        }
    }
    $cases = @($cases | Sort-Object { $_.CaseId } -CaseSensitive)
    $profile = [ordered]@{
        Host = $hostProfile
        Scenario = $manifest.Provenance.Scenario
        CaseIds = @($cases | ForEach-Object { $_.CaseId })
    }
    $body = [ordered]@{
        SchemaVersion = 1
        Provenance = $manifest.Provenance
        Evidence = [ordered]@{ Runner = $manifest.Runner; ReportSha256 = $sourceHash }
        Profile = $profile
        ProfileId = Get-ResultHash $profile
        Cases = $cases
    }
    $run = [ordered]@{ Payload = $body; PayloadHash = Get-ResultHash $body }
    Assert-PerformanceRun $run
    return $run
}

function Assert-PerformanceRun {
    param($Run)
    Assert-Fields $Run @('Payload', 'PayloadHash')
    Assert-Hash $Run.PayloadHash
    $p = $Run.Payload
    Assert-Fields $p @('SchemaVersion', 'Provenance', 'Evidence', 'Profile', 'ProfileId', 'Cases')
    if (($p.SchemaVersion -isnot [int] -and $p.SchemaVersion -isnot [long]) -or
        $p.SchemaVersion -ne 1 -or $Run.PayloadHash -cne (Get-ResultHash $p)) { throw 'Invalid version or payload hash.' }
    Assert-Provenance $p.Provenance
    Assert-Fields $p.Evidence @('Runner', 'ReportSha256')
    Assert-Fields $p.Evidence.Runner @('Completed', 'ExitCode', 'Tool')
    Assert-Text $p.Evidence.Runner.Tool 'runner tool'
    Assert-Hash $p.Evidence.ReportSha256
    if ($p.Evidence.Runner.Completed -isnot [bool] -or -not $p.Evidence.Runner.Completed -or
        ($p.Evidence.Runner.ExitCode -isnot [int] -and $p.Evidence.Runner.ExitCode -isnot [long]) -or
        $p.Evidence.Runner.ExitCode -ne 0 -or $p.Evidence.Runner.Tool -cne 'checked-process-exit' -or
        $p.Evidence.ReportSha256 -cnotmatch '^[a-f0-9]{64}$') { throw 'Invalid runner evidence.' }
    Assert-Fields $p.Profile @('Host', 'Scenario', 'CaseIds')
    Assert-HostProfile $p.Profile.Host
    Assert-Text $p.Profile.Scenario 'profile scenario'
    Assert-Hash $p.ProfileId
    if ($p.ProfileId -cne (Get-ResultHash $p.Profile) -or $p.Profile.Scenario -cne $p.Provenance.Scenario) {
        throw 'Invalid compatibility profile.'
    }
    if ($p.Cases -isnot [array] -or $p.Cases.Count -eq 0) { throw 'Empty run.' }
    $ids = @()
    $selectors = @()
    foreach ($case in $p.Cases) {
        Assert-Fields $case @('CaseId', 'Identity', 'Samples', 'Mean', 'StandardDeviation', 'TimeUnit', 'AllocatedBytes', 'AllocationUnit')
        Assert-Fields $case.Identity @('FullName', 'Parameters', 'Job')
        Assert-Text $case.Identity.FullName 'case name'
        Assert-Text $case.Identity.Job 'case job'
        Assert-Hash $case.CaseId
        Assert-Text $case.TimeUnit 'time unit'
        Assert-Text $case.AllocationUnit 'allocation unit'
        if ($case.Identity.Parameters -isnot [string]) { throw 'Invalid case parameters.' }
        if ($case.CaseId -cne (Get-ResultHash $case.Identity) -or $case.TimeUnit -cne 'ns' -or
            $case.AllocationUnit -cne 'bytes/op') { throw 'Invalid case identity or units.' }
        Assert-Number $case.Samples 'sample count' -Positive
        if ([math]::Truncate($case.Samples) -ne $case.Samples) { throw 'Invalid sample count.' }
        Assert-Number $case.Mean 'mean' -Positive
        Assert-Number $case.StandardDeviation 'standard deviation'
        if ($null -ne $case.AllocatedBytes) { Assert-Number $case.AllocatedBytes 'allocation' }
        $ids += $case.CaseId
        $selectors += if ($p.Provenance.ExpectedCases -ccontains ('case:' + $case.CaseId)) {
            'case:' + $case.CaseId
        }
        else {
            if ($case.Identity.Parameters -cne '') { throw 'Parameterized cases require exact case:<CaseId> expected selectors.' }
            $case.Identity.FullName
        }
    }
    if (@($ids | Sort-Object -Unique -CaseSensitive).Count -ne $ids.Count) { throw 'Duplicate benchmark case.' }
    if ((Get-CanonicalJson @($ids | Sort-Object -CaseSensitive)) -cne (Get-CanonicalJson $p.Profile.CaseIds)) {
        throw 'Case set does not match compatibility profile.'
    }
    if (@($selectors | Sort-Object -Unique -CaseSensitive).Count -ne $selectors.Count -or
        (Get-CanonicalJson @($selectors | Sort-Object -CaseSensitive)) -cne
        (Get-CanonicalJson @($p.Provenance.ExpectedCases | Sort-Object -CaseSensitive))) {
        throw 'Incomplete or unexpected benchmark set.'
    }
}

function Select-UniqueRuns {
    param([array]$Runs)
    $seen = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
    foreach ($run in $Runs) {
        Assert-PerformanceRun $run
        $id = $run.Payload.Provenance.RunId
        if ($seen.ContainsKey($id) -and $seen[$id].PayloadHash -cne $run.PayloadHash) {
            throw 'Conflicting payloads for the same RunId.'
        }
        $seen[$id] = $run
    }
    return @($seen.Values | Sort-Object { $_.Payload.Provenance.RunId } -CaseSensitive)
}

function Save-LocalPerformanceRun {
    param($Run, [string]$Directory)
    Assert-PerformanceRun $Run
    $null = New-Item -ItemType Directory -Path $Directory -Force
    $path = Join-Path $Directory ((Get-ResultHash $Run.Payload.Provenance.RunId) + '.json')
    # CreateNew prevents concurrent writers from silently replacing a run.
    try {
        $stream = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    }
    catch [IO.IOException] {
        if (-not (Test-Path -LiteralPath $path)) { throw }
        $null = Select-UniqueRuns @((Read-ResultJson $path), $Run)
        return 'Replay'
    }
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes((Get-CanonicalJson $Run))
        $stream.Write($bytes)
        $stream.Flush($true)
    }
    finally { $stream.Dispose() }
    return 'Stored'
}

function Get-LocalPerformanceRuns {
    param([string]$Directory)
    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) { return @() }
    $runs = @(Get-ChildItem -LiteralPath $Directory -Filter '*.json' -File | ForEach-Object { Read-ResultJson $_.FullName })
    return @(Select-UniqueRuns $runs)
}

function Compare-PerformanceRuns {
    param($Candidate, [array]$Runs, [double]$ThresholdPercent = 10)
    Assert-PerformanceRun $Candidate
    Assert-Number $ThresholdPercent 'threshold'
    $runs = @(Select-UniqueRuns @($Runs + @($Candidate)))
    $candidateTime = [DateTimeOffset]::Parse($Candidate.Payload.Provenance.Timestamp)
    $compatible = [Collections.Generic.List[object]]::new()
    foreach ($run in $runs) {
        if (
            $run.Payload.Provenance.RunId -cne $Candidate.Payload.Provenance.RunId -and
            $run.Payload.ProfileId -ceq $Candidate.Payload.ProfileId -and
            [DateTimeOffset]::Parse($run.Payload.Provenance.Timestamp) -lt $candidateTime) {
            $compatible.Add($run)
        }
    }
    $compatible.Sort([Comparison[object]] {
        param($left, $right)
        $byTime = [DateTimeOffset]::Compare([DateTimeOffset]::Parse($right.Payload.Provenance.Timestamp),
            [DateTimeOffset]::Parse($left.Payload.Provenance.Timestamp))
        if ($byTime -ne 0) { return $byTime }
        return [StringComparer]::Ordinal.Compare($left.Payload.Provenance.RunId, $right.Payload.Provenance.RunId)
    })
    if ($compatible.Count -eq 0) {
        return [ordered]@{ Status = 'Unavailable'; CandidateRunId = $Candidate.Payload.Provenance.RunId; BaselineRunId = $null; Cases = @() }
    }
    $baseline = $compatible[0]
    $regression = $false
    $comparisons = foreach ($case in $Candidate.Payload.Cases) {
        $previous = @($baseline.Payload.Cases | Where-Object { $_.CaseId -ceq $case.CaseId })[0]
        $timeChange = 100 * ($case.Mean - $previous.Mean) / $previous.Mean
        $allocationChange = $null
        $allocationStatus = 'Unavailable'
        if ($null -ne $case.AllocatedBytes -and $null -ne $previous.AllocatedBytes) {
            if ($previous.AllocatedBytes -eq 0) {
                $allocationStatus = if ($case.AllocatedBytes -gt 0) { 'Regression' } else { 'Pass' }
                if ($case.AllocatedBytes -eq 0) { $allocationChange = 0 }
            }
            else {
                $allocationChange = 100 * ($case.AllocatedBytes - $previous.AllocatedBytes) / $previous.AllocatedBytes
                $allocationStatus = if ($allocationChange -gt $ThresholdPercent) { 'Regression' } else { 'Pass' }
            }
        }
        $timeStatus = if ($timeChange -gt $ThresholdPercent) { 'Regression' } else { 'Pass' }
        if ($timeStatus -eq 'Regression' -or $allocationStatus -eq 'Regression') { $regression = $true }
        [ordered]@{ CaseId = $case.CaseId; FullName = $case.Identity.FullName; TimeChangePercent = $timeChange
            TimeStatus = $timeStatus; AllocationChangePercent = $allocationChange; AllocationStatus = $allocationStatus }
    }
    return [ordered]@{
        Status = $(if ($regression) { 'Regression' } else { 'Pass' })
        CandidateRunId = $Candidate.Payload.Provenance.RunId
        BaselineRunId = $baseline.Payload.Provenance.RunId
        ThresholdPercent = $ThresholdPercent
        Cases = @($comparisons)
    }
}

function Read-KustoConfiguration {
    param([string]$Path)
    $config = Read-ResultJson $Path
    Assert-Fields $config @('Endpoint', 'Database', 'Table', 'TokenEnvironmentVariable')
    foreach ($field in @('Endpoint', 'Database', 'Table', 'TokenEnvironmentVariable')) {
        Assert-Text $config[$field] $field
    }
    $uri = [uri]$config.Endpoint
    if (-not $uri.IsAbsoluteUri -or $uri.Scheme -cne 'https' -or $uri.UserInfo -or
        $uri.AbsolutePath -ne '/' -or $uri.Query -or $uri.Fragment -or $uri.Port -ne 443) {
        throw 'Kusto Endpoint must be an HTTPS origin without userinfo, path, query, or fragment.'
    }
    if ($config.Table -cnotmatch '^[A-Za-z][A-Za-z0-9_]{0,127}$' -or
        $config.TokenEnvironmentVariable -cnotmatch '^[A-Za-z_][A-Za-z0-9_]*$') { throw 'Invalid table or token variable identifier.' }
    return $config
}

function Invoke-KustoRequest {
    param($Configuration, [string]$Route, $Body, [scriptblock]$Transport)
    $token = [Environment]::GetEnvironmentVariable($Configuration.TokenEnvironmentVariable)
    if ([string]::IsNullOrWhiteSpace($token) -or $token -match '[\r\n]') { throw 'A runtime bearer token is required.' }
    $request = @{
        Uri = $Configuration.Endpoint.TrimEnd('/') + $Route
        Method = 'Post'
        Headers = @{ Authorization = "Bearer $token" }
        ContentType = 'application/json'
        Body = Get-CanonicalJson $Body
        TimeoutSec = 60
        MaximumRedirection = 0
    }
    try {
        $response = if ($Transport) { & $Transport $request } else { Invoke-RestMethod @request }
        if ($response -isnot [System.Collections.IDictionary]) {
            $response = ConvertFrom-ResultJson ($response | ConvertTo-Json -Depth 100)
        }
        if ($null -eq $response -or $response.Contains('error') -or $response.Contains('Exceptions')) { throw 'Backend error.' }
        if ($response.Contains('Tables')) {
            foreach ($table in $response.Tables) {
                if ($table.Contains('TableName') -and 'QueryStatus' -ceq $table.TableName) {
                    $severityIndex = [array]::IndexOf(@($table.Columns | ForEach-Object { $_.ColumnName }), 'Severity')
                    if ($severityIndex -lt 0) { throw 'Invalid Kusto status shape.' }
                    foreach ($row in $table.Rows) {
                        if ($null -eq $row[$severityIndex] -or [int]$row[$severityIndex] -le 2) {
                            throw 'Kusto reported partial failure.'
                        }
                    }
                }
            }
        }
        return $response
    }
    catch { throw 'Kusto request failed (authentication, transport, or backend error). No credentials or response body are logged.' }
}

function Get-KustoPerformanceRuns {
    param($Configuration, [string]$RunId, $Candidate, [scriptblock]$Transport)
    if ($Candidate) {
        Assert-PerformanceRun $Candidate
        $declaration = 'declare query_parameters(profile:string, before:datetime, candidate:string);'
        $filter = 'where ProfileId == profile and Timestamp < before or RunId == candidate'
        $parameters = @{ profile = $Candidate.Payload.ProfileId; before = $Candidate.Payload.Provenance.Timestamp; candidate = $Candidate.Payload.Provenance.RunId }
    }
    else {
        Assert-Text $RunId 'RunId'
        $declaration = 'declare query_parameters(run:string);'
        $filter = 'where RunId == run'
        $parameters = @{ run = $RunId }
    }
    $body = @{
        db = $Configuration.Database
        csl = "$declaration`n$($Configuration.Table) | $filter | project Envelope"
        properties = Get-CanonicalJson @{ Parameters = $parameters; Options = @{ notruncation = $true } }
    }
    $response = Invoke-KustoRequest $Configuration '/v1/rest/query' $body $Transport
    if (-not $response.Contains('Tables')) { throw 'Missing Kusto query tables.' }
    $primary = @($response.Tables | Where-Object { 'Table_0' -ceq $_.TableName -or 'PrimaryResult' -ceq $_.TableName })
    if ($primary.Count -ne 1 -or $primary[0].Columns.Count -ne 1 -or 'Envelope' -cne $primary[0].Columns[0].ColumnName) {
        throw 'Unexpected Kusto query shape.'
    }
    $runs = foreach ($row in $primary[0].Rows) {
        if ($row.Count -ne 1) { throw 'Unexpected Kusto row shape.' }
        $run = $row[0]
        if ($run -is [string]) { $run = ConvertFrom-ResultJson $run }
        $run
    }
    $unique = @(Select-UniqueRuns @($runs))
    foreach ($run in $unique) {
        if ($Candidate) {
            if ($run.Payload.Provenance.RunId -cne $Candidate.Payload.Provenance.RunId -and
                ($run.Payload.ProfileId -cne $Candidate.Payload.ProfileId -or
                [DateTimeOffset]::Parse($run.Payload.Provenance.Timestamp) -ge
                [DateTimeOffset]::Parse($Candidate.Payload.Provenance.Timestamp))) {
                throw 'Kusto returned a run outside the requested baseline scope.'
            }
        }
        elseif ($run.Payload.Provenance.RunId -cne $RunId) { throw 'Kusto returned an unexpected RunId.' }
    }
    return $unique
}

function Save-KustoPerformanceRun {
    param($Run, $Configuration, [scriptblock]$Transport)
    Assert-PerformanceRun $Run
    $existing = @(Get-KustoPerformanceRuns -Configuration $Configuration -RunId $Run.Payload.Provenance.RunId -Transport $Transport)
    $null = Select-UniqueRuns @($existing + @($Run))
    if ($existing.Count -gt 0) { return 'Replay' }
    $row = [ordered]@{
        RunId = $Run.Payload.Provenance.RunId; PayloadHash = $Run.PayloadHash
        Timestamp = $Run.Payload.Provenance.Timestamp; ProfileId = $Run.Payload.ProfileId; Envelope = $Run
    }
    $body = @{
        db = $Configuration.Database
        csl = ".ingest inline into table $($Configuration.Table) with (format='multijson') <|`n$(Get-CanonicalJson $row)"
    }
    $response = Invoke-KustoRequest $Configuration '/v1/rest/mgmt' $body $Transport
    if (-not $response.Contains('Tables') -or $response.Tables.Count -eq 0 -or $response.Tables[0].Rows.Count -eq 0) {
        throw 'Kusto did not acknowledge ingestion.'
    }
    $table = $response.Tables[0]
    $extentIndex = [array]::IndexOf(@($table.Columns | ForEach-Object { $_.ColumnName }), 'ExtentId')
    if ($extentIndex -lt 0) { throw 'Kusto ingestion acknowledgment is missing ExtentId.' }
    foreach ($row in $table.Rows) {
        $extent = [guid]$row[$extentIndex]
        if ($extent -eq [guid]::Empty) { throw 'Kusto ingestion created no extent.' }
    }
    return 'Submitted'
}

Export-ModuleMember -Function ConvertTo-PerformanceRun, Assert-PerformanceRun, Save-LocalPerformanceRun,
    Get-LocalPerformanceRuns, Compare-PerformanceRuns, Read-KustoConfiguration, Get-KustoPerformanceRuns,
    Save-KustoPerformanceRun, Read-ResultJson, Get-CanonicalJson, Get-ResultHash, Assert-Provenance
