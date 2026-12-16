# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.
#requires -Version 7.3

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $CertificatePath
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$Config = Join-Path $PSScriptRoot 'appsettings.json'
$NativeConsole = Join-Path $PSScriptRoot 'build\Release\IdWebNativeConsole.exe'
$CertificatePath = (Resolve-Path -LiteralPath $CertificatePath).Path
$NativeConsole = (Resolve-Path -LiteralPath $NativeConsole).Path
$FrontendClientId = 'a599ce88-0a5f-4a6e-beca-e67d3fc427f4'
$ApiScope = 'api://a021aff4-57ad-453a-bae8-e4192e5860f3/access_as_user'
$RedirectUri = 'http://localhost:3110/signin-oidc'
$project = Join-Path $PSScriptRoot 'CredentialsAcquirer\CredentialsAcquirer.csproj'
dotnet build $project --configuration Release --framework net10.0 --verbosity quiet
if ($LASTEXITCODE -ne 0) { throw 'CredentialsAcquirer build failed.' }

$acquirer = Join-Path $PSScriptRoot 'CredentialsAcquirer\bin\Release\net10.0\CredentialsAcquirer.dll'
$helperArguments = @('--config', $Config, '--certificate-path', $CertificatePath,
    '--frontend-client-id', $FrontendClientId, '--api-scope', $ApiScope,
    '--redirect-uri', $RedirectUri,
    '--scope', 'https://graph.microsoft.com/.default')
function Get-NativeInput([string] $Mode) {
    $value = @(dotnet $acquirer $Mode @helperArguments)
    if ($LASTEXITCODE -ne 0 -or $value.Count -ne 1 -or [string]::IsNullOrWhiteSpace($value[0])) {
        throw "CredentialsAcquirer failed for $Mode; native console was not started."
    }
    return $value[0]
}

$exitCode = 1
try {
    $nativeArguments = @('--config', $Config,
        '--client-id', '4ebc2cfc-14bf-4c88-9678-26543ec1c59d',
        '--tenant', 'id4slab1.onmicrosoft.com', '--scope', 'https://graph.microsoft.com/.default',
        '--client-claims', '{"custom_claim_one":"value_one","custom_claim_two":"value_two"}')
    $userToken = Get-NativeInput '--user-token'
    $nativeArguments += @('--user-token', $userToken)
    $certificate = Get-NativeInput '--certificate'
    $clientAssertion = Get-NativeInput '--client-assertion'
    $nativeArguments += @('--certificate', $certificate, '--assertion', $clientAssertion)
    & $NativeConsole @nativeArguments
    $exitCode = $LASTEXITCODE
}
finally {
    $userToken = $null
    $certificate = $null
    $clientAssertion = $null
    $nativeArguments = $null
}
exit $exitCode
