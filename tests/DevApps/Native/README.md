# Native IdWeb scenarios

The C++17 console runs numbered scenarios sequentially: configured certificate
app headers (sync/async), user OBO, custom assertion claims, a request-local
certificate, a host-signed application assertion, then app-only and user OBO
downstream calls (sync/async). Scenarios requiring optional input files report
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
input files below.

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
  --user-token-file <user.jwt> --client-claims-file <claims.json> `
  --client-id <runtime-client-id> --certificate-file <certificate.base64> `
  --assertion-file <client-assertion.jwt> --tenant <runtime-tenant-id> `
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

Credential/user files must remain out of source control and be access-controlled.
Do not put private-key base64 or other secrets into the checked-in configuration.
The sample prints statuses and correlation GUIDs, never tokens, assertions,
response bodies or provider error text. Its callbacks retain their state until
completion and release each owned result with `IdWeb::ResultPtr`.
The example's downstream operations are GET requests; named service options
select the HTTP method, scopes and destination.

## Automated tests

The xUnit suite covers acquisition, downstream calls, ABI, marshalling and
lifetime behavior using mocked transports, without live credentials or network:

```powershell
dotnet test .\tests\Microsoft.Identity.Web.NativeAOT.Tests\Microsoft.Identity.Web.NativeAOT.Tests.csproj -f net10.0
```
