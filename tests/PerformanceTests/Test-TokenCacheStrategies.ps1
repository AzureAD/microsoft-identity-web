#requires -Version 7.4
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

param(
    [string]$BenchmarkAssembly = (Join-Path $PSScriptRoot '..\..\benchmark\bin\Release\net8.0\Benchmarks.dll')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$assemblyPath = (Resolve-Path -LiteralPath $BenchmarkAssembly).Path
& dotnet $assemblyPath --validate-token-cache-strategies
if ($LASTEXITCODE -ne 0) {
    throw "IdWeb cache strategy correctness validation failed with exit code $LASTEXITCODE."
}
