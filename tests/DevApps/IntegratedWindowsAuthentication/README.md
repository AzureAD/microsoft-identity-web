# Manual Integrated Windows Authentication test

This opt-in console app exercises managed Microsoft.Identity.Web, rather than calling
MSAL's acquisition API directly. Like MSAL.NET's IWA developer test app, it acquires
a real delegated access token and calls Microsoft Graph `/me`.

The app prints expiration, correlation ID, and the Graph user object ID, but never
prints access tokens, refresh tokens, authorization headers, or raw server responses.
It targets the Microsoft Entra public cloud.

## Prerequisites

- Windows with a domain-connected environment and the intended AD-backed,
  **federated** work account. An Entra-only account or Entra join alone is not enough.
- Network access to the federation service and Microsoft Entra/Microsoft Graph.
- A test app registration with **Allow public client flows** enabled, delegated
  Microsoft Graph `User.Read` permission, and consent granted before running.
  No client secret, certificate, or redirect URI is required for IWA.
- The .NET 8 SDK or a later SDK with the .NET 8 runtime available.

IWA is deprecated by MSAL in favor of WAM for new desktop applications. This app
tests existing IWA deployments; it never falls back to WAM, a browser, device code,
or username/password authentication.

## Run

From the repository root in PowerShell:

```powershell
$env:AzureAd__TenantId = '<test-tenant-guid-or-verified-domain>'
$env:AzureAd__ClientId = '<public-client-application-guid>'

# Optional: discovery hint for the current Windows user, not impersonation.
$env:Iwa__Username = 'user@contoso.com'

# Recommended: independently obtain the expected user's Entra object ID.
$env:Iwa__ExpectedObjectId = '<expected-user-object-guid>'

dotnet run --project .\tests\DevApps\IntegratedWindowsAuthentication\IntegratedWindowsAuthentication.csproj -f net8.0
```

Omit/unset `Iwa__Username` to test automatic Windows username discovery. Omit/unset
`Iwa__ExpectedObjectId` to skip the identity comparison. The app reads configuration
through `TokenAcquirerFactory`, including environment variables; environment variables
override any `appsettings.json` beside the executable.

For offline usage information:

```powershell
dotnet run --project .\tests\DevApps\IntegratedWindowsAuthentication\IntegratedWindowsAuthentication.csproj -f net8.0 -- --help
```

## What to verify

- A fresh process acquires a token without entering a password or opening a UI.
- Graph `/me` succeeds and, when configured, matches `Iwa__ExpectedObjectId`.
- Both automatic username discovery and an explicit hint work in the supported lab.
- Repeat under each intended Windows account and the actual hosting context.
  A username hint does **not** make a service act as the interactive desktop user.
- Missing consent and policies requiring interaction produce a challenge, without
  fallback. Unreachable federation endpoints fail rather than reporting success.

Do not disable production MFA or Conditional Access policies to make this test pass.
Use an approved test environment and treat policy challenges as expected failures.
The authentication and Graph calls share a two-minute cancellation timeout.

Exit codes: `0` success/help; `2` invalid configuration/platform/arguments;
`3` authentication failure, challenge, or timeout; `4` HTTP/Graph/identity-check failure.

This app is not an automated test and must not run as part of ordinary CI.
Automated, network-free coverage is in
`tests\Microsoft.Identity.Web.Test\IntegratedWindowsAuthenticationTests.cs`.

References:

- [MSAL.NET IWA developer test app](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/blob/main/tests/devapps/NetCoreTestApp/Program.cs)
- [MSAL.NET IWA requirements](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/desktop-mobile/integrated-windows-authentication)
