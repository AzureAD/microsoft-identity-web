# Native IdWeb scenarios

The C++17 console runs numbered scenarios sequentially: configured certificate
app headers (sync/async), user OBO, custom assertion claims, a request-local
certificate, a host-signed application assertion, then app-only and user OBO
downstream calls (sync/async). Scenarios requiring optional inputs report
why they were skipped. A failed scenario does not prevent the remaining ones
from running; the process returns nonzero if any executed scenario failed.

The sample calls the ABI directly and links at build time. On Windows it links
the published import `.lib`; this is not static embedding of the Native AOT
runtime, and the DLL remains a runtime dependency. Linux links the published
shared library.

## Build

From the repository root, publish first and supply that directory to CMake:

```powershell
$nativeDirectory = Join-Path (Get-Location) 'tests\DevApps\Native\build\idweb'
dotnet publish .\src\Microsoft.Identity.Web.NativeAOT\Microsoft.Identity.Web.NativeAOT.csproj -f net10.0 -c Release -r win-x64 -o $nativeDirectory
cmake -S .\tests\DevApps\Native -B .\tests\DevApps\Native\build "-DIDWEB_NATIVE_DIR=$nativeDirectory"
cmake --build .\tests\DevApps\Native\build --config Release
```

The Windows publish includes the import library. CMake copies `appsettings.json`
and the IdWeb DLL next to the executable. Deploy any additional native dependencies needed by your
configured credential providers from the publish directory. On Linux use a
matching Linux RID and the corresponding CMake executable path.

## Run

Run without arguments to read `appsettings.json` from the current working
directory. From the repository root:

```powershell
Push-Location .\tests\DevApps\Native\build\Release
.\IdWebNativeConsole.exe
Pop-Location
```

An explicit `--config` overrides the default or positional path.

The supplied configuration uses the same ID4SLab1 application and certificate
store reference as the managed daemon DevApps. The machine must already have
`CN=LabAuth.MSIDLab.com`, including its accessible private key, in
`LocalMachine\My`, and the caller must have access to that lab tenant. No private
key is included or installed by the sample. App-only calls read Graph `users`,
matching the managed Graph daemon sample. Missing credentials or permissions
produce failures, not simulated success. Optional scenarios still require the
input values below.

The lab configuration explicitly disables `SendX5C`, matching the managed
daemon samples' thumbprint-based certificate authentication. The certificate
must be valid and registered for that application. If Entra rejects it with
`AADSTS700027`, use an updated, registered lab certificate or your own
application configuration; the sample does not provision or rotate credentials.

To use your own application, edit the deployed `appsettings.json` (CMake
regeneration refreshes it from the source configuration), or pass an explicit configuration path.
Copy `appsettings.json` to an access-controlled local file. Replace the lab
tenant/client values and certificate-store selection with your application's
settings; alternatively use a supported managed certificate loader.
Grant/consent the permissions required by the configured Graph endpoints
(`users` for app-only and `me` for delegated access).

```powershell
# Runs configured app-only header and downstream scenarios; optional scenarios are skipped.
.\tests\DevApps\Native\build\Release\IdWebNativeConsole.exe --config <config.json>

# Runs every scenario, including OBO, custom claims and runtime credentials.
.\tests\DevApps\Native\build\Release\IdWebNativeConsole.exe --config <config.json> `
  --user-token $userToken --client-claims '{"custom_claim_one":"value_one","custom_claim_two":"value_two"}' `
  --client-id <runtime-client-id> --certificate $certificate `
  --assertion $clientAssertion --tenant <runtime-tenant-id> `
  --scope https://graph.microsoft.com/.default
```

`--tenant` and `--scope` override the runtime-certificate scenario's tenant and
resource. Other scenarios use their configured named application and scopes.
The host must authenticate and authorize the user's JWT for the middle tier
before supplying it; IdWeb Native AOT only parses it for OBO.
The host-signed application assertion must have future `exp`, matching
configured-client `iss`/`sub`, and a signature. Its signature is not validated
by the adapter. It is distinct from the user's OBO assertion and is not
provider-cached. The custom-claims scenario uses certificate-based assertion
generation; an already signed JWT cannot be modified.

Do not put private-key base64 or other secrets into the checked-in configuration.
The native console prints statuses, correlation GUIDs, bounded header/response
previews and failure diagnostics. Those diagnostics may contain sensitive data;
do not collect them in shared logs. Its callbacks retain their state until
completion and release each owned result with `IdWeb::ResultPtr`.
The example's downstream operations are GET requests; named service options
select the HTTP method, scopes and destination.

## mTLS PoP

```powershell
.\tests\DevApps\Native\build\Release\IdWebNativeConsole.exe --config <config.json> --mtls-pop
```

On Linux, pass the same flag to the Linux executable. Configure a Linux-accessible
certificate source, such as `Path`, instead of the Windows certificate store.
`ProtocolScheme: "MTLS_POP"` requests an application token bound to a certificate;
it is not OBO or certificate-only mTLS. Ordinary scenarios still use Bearer tokens.

On Windows, scenario 11 takes independent ownership of the returned
`PCCERT_CONTEXT` and releases it with `CertFreeCertificateContext`, separately
from `IdWeb::ResultPtr`. A host sending its own HTTP request must present this
certificate during TLS and send the returned Authorization header. On Linux,
the header result has no native certificate context; scenario 12 lets managed
IdWeb present the binding certificate through its mTLS HTTP client.

The service can alternatively configure `AcquireTokenOptions.ManagedIdentity`
for an IMDS v2-capable Azure VM/VMSS, or use a
`SignedAssertionFromManagedIdentity` application credential for federation.
Those paths require the corresponding Azure identity configuration; the
checked-in example uses the existing application certificate. For Azure Key
Vault, configure `ExtraHeaderParameters: { "x-ms-tokenboundauth": "true" }` on
the named service and use its vault URL and `https://vault.azure.net/.default`
scope.

## Preparing inputs for every scenario

### Managed helper and runners

`CredentialsAcquirer` is a standalone managed console app with three modes.
Each prints **only the requested value** to stdout; no credential files are
written. Capture stdout rather than displaying it or redirecting it to a file.
Prompts and failures go to stderr, and failure returns a nonzero exit code.

| Mode | Output | Implementation |
|---|---|---|
| `--user-token` | Delegated API access token | Managed IdWeb web sign-in and `GetAccessTokenForUserAsync` for the requested API scope. |
| `--certificate` | Passwordless private-key PKCS#12 encoded as base64 | Managed IdWeb certificate loader and export of the supplied PFX. |
| `--client-assertion` | Certificate-signed application assertion | Managed IdWeb app-token acquisition; captures the assertion actually sent by its MSAL HTTP client. |

The tool uses `AzureAd` for the authority, tenant and application identity.
`--certificate-path` selects a passwordless input PFX instead of the configured
certificate source. `--scope` supplies the app-token resource scope when acquiring
a client assertion. Prompts/errors go to stderr; stdout contains the requested
credential only.

User-token mode uses a confidential web frontend, its certificate and a registered
loopback `--redirect-uri`. It temporarily hosts the callback, opens the browser
and stops after completion, cancellation or a five-minute timeout. Token caching
and Data Protection are in memory; the access token is printed only to stdout,
never returned to the browser.

The PowerShell 7.3+ and Bash runners build the helper, capture its outputs into
local variables, and pass them as arguments to the already-built native console:

```powershell
.\tests\DevApps\Native\run-all.ps1 -CertificatePath '<path to passwordless PFX>'
```

```bash
bash tests/DevApps/Native/run-all.sh --certificate-path '<path to passwordless PFX>'
```

The frontend client ID, target API scope, loopback callback, tenant, runtime client ID, custom claims
and Graph `.default` scope are hardcoded in both runners. There is no OBO skip
switch: the runners always acquire a user token and pass all input values.
Interactive sign-in is still required.

The runners reuse the existing managed `WebAppCallsWebApiCallsGraph` registrations:

| Role | Existing application |
|---|---|
| Web frontend | `a599ce88-0a5f-4a6e-beca-e67d3fc427f4` |
| Native OBO middle tier (`Applications:Obo`) | `a021aff4-57ad-453a-bae8-e4192e5860f3` |
| Default app-only identity (`AzureAd`) | `4ebc2cfc-14bf-4c88-9678-26543ec1c59d` |

The frontend requests
`api://a021aff4-57ad-453a-bae8-e4192e5860f3/access_as_user` and uses the already
registered `http://localhost:3110/signin-oidc` callback. Keep port 3110 free.
Read-only Graph inspection confirmed existing consent for the frontend's API
scope and the middle tier's Graph `User.Read` permission. Both OBO registrations
already trust the supplied LabAuth certificate. No registrations, credentials,
redirects or consent are created or modified by the tool or runners.
Neither runner writes credentials to disk or configures environment variables.
Credentials passed as arguments can be observed by process-listing and
diagnostic tools. Use this only as a local development sample. Do not use shell
tracing (`set -x`), PowerShell transcripts, or shared logs for these commands.

To capture an individual value manually after building the helper:

```powershell
$acquirer = '.\tests\DevApps\Native\CredentialsAcquirer\bin\Release\net10.0\CredentialsAcquirer.dll'
$userToken = dotnet $acquirer --config .\tests\DevApps\Native\appsettings.json `
  --user-token --frontend-client-id '<registered web frontend ID>' --api-scope '<native API scope>' `
  --redirect-uri '<registered loopback callback>' --certificate-path '<passwordless PFX>'
if ($LASTEXITCODE -ne 0) { throw 'User assertion acquisition failed.' }
.\tests\DevApps\Native\build\Release\IdWebNativeConsole.exe `
  --config .\tests\DevApps\Native\appsettings.json --user-token $userToken
$userToken = $null
```

### Native input formats

The switches below accept values directly, not paths to credential files.

| Parameter | Scenarios | Required value |
|---|---|---|
| `--user-token` | 3, 9, 10 | An unexpired, unencrypted delegated **access token for the native API**, without `Bearer `. Not an ID token, Graph token or application token. |
| `--client-claims` | 4 | A raw JSON object, for example `{"custom_claim_one":"value_one","custom_claim_two":"value_two"}`. Do not override standard assertion claims. |
| `--client-id` | 5 | The application ID associated with the exported certificate. Reuse `AzureAd.ClientId` to exercise request-local credentials without creating another registration. |
| `--certificate` | 5 | Base64 passwordless PKCS#12/PFX with the certificate **and private key**. Not PEM, public `.cer` or thumbprint. |
| `--assertion` | 6 | A certificate-signed client assertion for `AzureAd.ClientId`; its audience is the Entra **token endpoint**, not Graph or your API. |
| `--tenant`, `--scope` | 5 | Optional overrides. Reuse `AzureAd.TenantId` and `https://graph.microsoft.com/.default` for the current configuration. |

### Delegated user token for OBO

The OBO flow has two application identities: a frontend that signs in the user,
and the native application's middle-tier identity. The frontend requests a scope
exposed by the **middle-tier application**. In this configuration that is
`Applications:Obo`, not the default app-only `AzureAd` registration. The resulting access token is the
`--user-token` input. The native application then exchanges it for the
configured Graph `User.Read` token used by scenarios 3, 9 and 10.

Use an existing exposed scope if available. Otherwise the native application's
registration must expose a delegated API scope, and a frontend registration
must have permission/consent to request it. The native application's
registration also needs the delegated Graph `User.Read` permission and consent.
The frontend's browser redirect must be registered. Application-only Graph
permissions that make scenarios 1/2/7/8 work do not replace these delegated
permissions. This sample does not create registrations or grant consent.
Find the Application ID URI and enabled scope under the native application's
**App registrations > Expose an API** page. Use that exact combined scope;
`api://<clientId>/access_as_user` is an example, not a guarantee that it already
exists on the lab registration.

The managed IdWeb example
`tests\DevApps\WebAppCallsWebApiCallsGraph\Client\Controllers\HomeController.cs:54`
obtains an API access token with `GetAccessTokenForUserAsync`; its
`TodoListService\Controllers\TodoListController.cs:57` performs the downstream
OBO acquisition. `CredentialsAcquirer` follows that frontend's managed
`AddMicrosoftIdentityWebApp` / `EnableTokenAcquisitionToCallDownstreamApi` pattern,
and the native `Obo` service selects the same middle-tier identity through
`AcquireTokenOptions.AuthenticationOptionsName`. The default app-only identity
and its Graph `users` calls remain unchanged.

Do not use the username/password flow as the general recipe: it is unsuitable
for MFA/Conditional Access. Also do not use
the fabricated JWTs in unit tests; their signatures are not valid Entra user
credentials. The host must validate and authorize the real user token for the
native application before supplying it.

### Certificate and assertion requirements

The supplied PFX is loaded in memory with an exportable private key; no certificate
is installed into a store. The application identity still comes from `AzureAd`.
When `--certificate-path` is omitted, the configured certificate source is used;
its private key must be exportable for `--certificate`. Acquire the client assertion immediately before
starting the native console; its expiration is controlled by managed MSAL.
The `--client-assertion` mode makes a real app-token request to validate the
credential and capture the SDK-signed assertion. Signing does not itself grant
permissions.

Sources for the input formats:

- IdWeb `tests\Microsoft.Identity.Web.NativeAOT.Tests\NativeHeaderAcquisitionTests.cs`
  (`CreateCertificate`) exports PKCS#12 and base64-encodes it; those self-signed
  test certificates are only for mocked endpoints, not live Entra.
- IdWeb `tests\Microsoft.Identity.Web.Test\TokenAcquisitionAuthorityTests.cs:884-896`
  supplies a JSON object of custom claims through `IDWEB_CLIENT_ASSERTION_CLAIMS`.
- [Entra certificate-credential format](https://learn.microsoft.com/en-us/entra/identity-platform/certificate-credentials)
  describes application assertions with token-endpoint `aud`, client-ID
  `iss`/`sub`, expiry and `jti`. This helper delegates assertion construction
  to managed IdWeb/MSAL.
- [Entra OBO flow](https://learn.microsoft.com/en-us/entra/identity-platform/v2-oauth2-on-behalf-of-flow)
  explains why the incoming user token must target the middle-tier API.

Success still requires valid registration, consent, credentials and user
authentication; the runners do not provision resources or fabricate tokens.

## Automated tests

The xUnit suite covers acquisition, downstream calls, ABI, marshalling and
lifetime behavior using mocked transports, without live credentials or network:

```powershell
dotnet test .\tests\Microsoft.Identity.Web.NativeAOT.Tests\Microsoft.Identity.Web.NativeAOT.Tests.csproj -f net10.0
```
