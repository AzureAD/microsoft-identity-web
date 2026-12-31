# Microsoft.Identity.Web.NativeAOT

> Note: Microsoft.Identity.Web Native AOT is under construction and not ready
> for production consumption yet. API and configuration are for informational
> purposes only.

A native shared library for C and C++ applications to acquire authorization
headers, call downstream APIs and validate inbound Bearer access tokens using
Microsoft.Identity.Web and MSAL. OIDC metadata is retrieved on demand or
prefetched before the first validation.

The library targets .NET 10 and is published with Native AOT. An installed .NET
runtime is not required; the library includes compiled runtime code and requires
the target OS's TLS, cryptography and ICU dependencies.

## Getting started

1. Deploy the library and dependencies for the host OS and architecture.
2. Include [`IdWeb.h`](include/IdWeb.h) and link or load the library.
3. Call `IdWebConfigure` with UTF-8 JSON; a `NULL` section selects `AzureAd`.
   Check `errorCode` and free the result with `IdWebFreeControlResult`.
4. Validate a token, request a header or call a downstream API, and free the
   complete returned result.

```json
{
  "AzureAd": {
    "Instance": "https://login.microsoftonline.com/",
    "TenantId": "<tenant-id>",
    "ClientId": "<application-client-id>",
    "ClientCredentials": [
      {
        "SourceType": "KeyVault",
        "KeyVaultUrl": "https://<vault-name>.vault.azure.net",
        "KeyVaultCertificateName": "<certificate-name>"
      }
    ]
  },
  "DownstreamApis": {
    "Graph": {
      "BaseUrl": "https://graph.microsoft.com/v1.0/",
      "RelativePath": "users",
      "Scopes": ["https://graph.microsoft.com/.default"],
      "RequestAppToken": true
    }
  }
}
```

Grant the host identity access to the Key Vault certificate and its backing
secret. Key Vault authentication follows the managed credential loader's
environment requirements. Do not commit private keys or credentials to source
control.
Configuration success does not establish that credentials or endpoints will
accept an acquisition.

```cpp
IdWebDownstreamAuthorizationHeaderInput input{};
IdWeb::ResultPtr<IdWebDownstreamAuthorizationHeaderResult> result(
    IdWebGetAuthorizationHeaderUnauthenticated(&input, "Graph"));
if (result->httpResponseStatusCode == 200 && result->authorizationHeader != NULL)
{
    // Use result->authorizationHeader before result is freed.
}
```

## API and ownership

The header defines the complete C ABI, field limits and ownership contracts.
Use matching headers and binaries, default compiler packing and 32-bit enum
storage. Zero-initialize every complete input. No runtime ABI negotiation is
provided.

Unused structure positions are reserved; leave every reserved pointer NULL
and reserved count zero.

| Operation | Synchronous export |
|---|---|
| Header with caller-supplied user context | `IdWebGetAuthorizationHeader` |
| Header without inbound context | `IdWebGetAuthorizationHeaderUnauthenticated` |
| HTTP with caller-supplied user context | `IdWebCallDownstreamApi` |
| HTTP without inbound context | `IdWebCallDownstreamApiUnauthenticated` |

Each operation also has an `Async` export. **Unauthenticated means no inbound
user context**, not necessarily an anonymous outbound request. Acquisition and
downstream calls do not validate inbound tokens, authorize callers or provide
interactive UI. The host must authenticate and authorize the caller before
supplying a context; use the validation API for Bearer authentication. JWT
parsing alone does not validate its signature, issuer, audience or expiration.

Strings, request bodies and response bodies are zero-terminated UTF-8.
`inputBody` and `downstreamApiResult` cannot contain embedded zero bytes;
NULL omits the request body or indicates an unavailable response body.
Input pointers remain readable until synchronous return or async submission
return. Async submission deep-copies inputs.

Exported functions use `__stdcall` on Windows and the platform default calling
convention elsewhere. Callbacks use the platform default calling convention.

Each result owns its strings and bytes in one allocation. Free the complete
result with the matching export. Synchronous exports return read-only
`const Result*` pointers; free exports accept these pointers without casting:

| Result | Free export |
|---|---|
| Authorization header | `IdWebFreeDownstreamAuthorizationHeaderResult` |
| Downstream HTTP | `IdWebFreeDownstreamApiResult` |
| Configuration/control | `IdWebFreeControlResult` |
| Log message | `IdWebFreeLogMessageCallbackContext` |
| Validation outcome | `IdWebFreeValidationResult` |

The matching free exports release the allocation without wiping its contents.
Alternatively, use `CoTaskMemFree` on Windows, `free` on Linux or C++
`IdWeb::ResultPtr<T>`; these also release it without wiping.
Never free embedded pointers separately.

`ResultPtr<T>` is a const, noncopyable and nonmovable owner. Construct it
directly from a returned result pointer and let it release the allocation at
scope exit; its const qualification prevents `reset()` and `release()`.

Async exports return `void` and normally invoke completion exactly once on
success or failure with `(result, callerContext)`, possibly inline before
the export returns. Free the completion result with the same free export used
for synchronous results. Callbacks can run concurrently, have no thread affinity,
may reenter APIs, and must not throw or block indefinitely.

Recoverable failures return owned error results; managed exceptions do not
unwind through the ABI. Boundary exceptions are logged and error-result delivery
is attempted; exceptions from the final fallback are contained rather than
explicitly terminating the process. If allocation or callback delivery makes
safe reporting impossible, synchronous exports may return NULL and asynchronous
completion may be unavailable. A missing completion callback is logged and the
request is not started. Invalid pointers, double frees and process-corrupting
runtime faults are not recoverable input errors.

Control results use integer `errorCode` values, not an enum:
0 for success, 100 for configuration errors and 200 for logging callback
errors. [OIDC metadata prefetch](#oidc-metadata-prefetch) uses codes 1 through 6.
These codes are separate from operation HTTP status codes.
A failed logging drain does not permit releasing callback
code or context.

## Configuration and acquisition

`IdWebConfigure` installs a valid configuration atomically. Operations in
progress keep the configuration they started with. Error `100` rejects the
supplied configuration without changing the active environment. A startup
prefetch error means the supplied configuration is active, but metadata
warm-up failed. See [OIDC metadata prefetch](#oidc-metadata-prefetch) for
the result codes and retry behavior.

Configuration follows managed IdWeb options. Use `AzureAd` for the selected
application and `DownstreamApis` for named downstream services. Arbitrary
managed plugin activation is not supported under AOT.

Configure additional applications as root sections with credentials and
`Instance` or `Authority`, or under `Applications`. A nonempty `Name` on a root
application is its named selector; other root applications use the section key.
The selected application (`AzureAd` by default) also supplies the default unnamed
options, matching managed IdWeb. Omit `AcquireTokenOptions.AuthenticationOptionsName`
or leave it null/empty to use those defaults; set it to an explicit name to select
another registered application. Application names
are case-sensitive, matching managed IdWeb named options, and must be unique;
unknown names fail. For example, `Other`, `other` and `OTHER` are distinct
selectors. Configuration keys and section lookup remain case-insensitive.
Downstream service selectors also match their registered managed option names
exactly; an unknown or differently cased selector fails rather than using defaults.
To configure applications whose selectors differ only by case, use distinct
root sections with explicit `Name` values; configuration keys themselves cannot
distinguish casing.
Application options default `SendX5C` to `true`; set `SendX5C` to `false`
explicitly to disable sending the certificate chain.

Header and HTTP inputs each contain a top-level `correlationId` and shared,
embedded `overrides`. `IdWebDownstreamApiOptionsOverrides` and
`IdWebAuthorizationHeaderOptionsOverrides` are C aliases for the same
layout.
Header inputs are not nested in HTTP inputs. HTTP-specific `contentType`,
`inputBody` and `acceptHeader` are top-level fields of
`IdWebDownstreamApiInput`; the HTTP path is `overrides.relativePath`.
The HTTP method is configured through the named service's `HttpMethod`.
Copying overrides copies values and borrowed pointers, not the memory
referenced by those pointers.

`IdWebValidationResult` can be an SDK-owned validation outcome or a borrowed
host-supplied exchange context. Its
first six fields, in order, are `httpResponseStatusCode`, `correlationId`,
`errorDescription`, `wwwAuthenticate`, `subjectToken` and `subjectTokenType`.
Its additional validation fields carry the authentication scheme, claims and
errors. Its `reserved*` members are unused layout placeholders.
The overrides likewise contain `reserved1` through `reserved8`. All reserved
fields are ignored placeholders, not supported options or validation data.
Acquisition exchanges `subjectToken` but does not perform inbound token
validation. The host remains responsible for authenticating and authorizing
the caller.

### Token-validation API

| Export | Purpose |
|---|---|
| `IdWebValidate` | Validates a token and returns an owned validation result. |
| `IdWebValidateAsync` | Validates a token and passes an owned validation result to the callback. |
| `IdWebPrefetchOpenIdConfigurationAsync` | Warms discovery and signing-key caches and passes an owned control result to the callback. |
| `IdWebFreeValidationResult` | Frees an SDK-owned result and its embedded data; accepts NULL. |

`IdWebValidationInput`, request headers, policy overrides, claims, error entries
and error-code values define the native token-validation contract.
Input fields and error-code declarations do
not imply support for PoP, certificate validation or authorization.
Inbound services are configured from the selected application section. Policy
resolution and JWT service registration belong to the internal managed IdWeb
policy layer; the native host manages configuration and runtime lifetime.
A validation-only host does not need `ClientCredentials` or `ManagedIdentity`:

```json
{
  "AzureAd": {
    "Instance": "https://login.microsoftonline.com/",
    "TenantId": "<tenant-id>",
    "ClientId": "<application-client-id>",
    "Audiences": ["<expected-token-audience>"],
    "Protocols": {
      "Bearer": {
        "TokenTypes": {
          "AccessToken": { "AppToken": true, "UserToken": true }
        }
      }
    }
  }
}
```

Use `Authority` instead of `Instance` and `TenantId` to specify an absolute
HTTPS authority. `Audience` and `Audiences` define accepted audiences; `ClientId`
is not implicitly added. At least one audience must be configured or supplied
by the trusted host for the request. `https://*.example.com/orders` matches
one subdomain, not `example.com` or `a.b.example.com`. A bare `*` does not
match arbitrary audiences. Comparison is case-sensitive and does not ignore a trailing
slash unless `AllowAudienceCaseInsensitivity` or `AllowAudienceTrailingSlashes`
is explicitly enabled. The managed Bearer options preserve original JWT claim
names and require signed tokens and issuer, audience, lifetime and expiration
validation, with the default five-minute clock skew. These authentication options
do not require `roles` or `scp`; the native host is responsible for authorization.

Optional `InboundPolicies` is an array of objects with nonempty `Label` values.
Use distinct labels: a named override selects the first case-insensitive match.
Policies inherit `ClientId`, `Instance`, `TenantId` and `Authority` from the
selected section. Root and policy audiences are combined. Nonempty per-policy
`ValidTenantIds` and `ValidApplicationIds` replace the inherited lists.
Protocol definitions inherit by name; a policy's `Bearer` definition replaces
the root `Bearer` definition. Each named policy must declare or inherit a
Bearer protocol. Without named policies or protocols, the implicit policy
accepts both application and user access tokens. `idtyp` must be `app` or
`user`, with the corresponding `AppToken` or `UserToken` flag enabled.
Set `Protocols.Bearer.TokenTypes.AccessToken.AllowMissingIdTypeClaim` to
`true` to also accept tokens without `idtyp`. This does not permit an
explicitly disallowed type. Roles and scopes do not determine token type.
Unsupported protocols, token types and policy settings are rejected.

Tokens require `tid` and, unless `AllowTokensWithoutOid` is enabled, a nonblank
`oid`. `ValidTenantIds` checks `tid`. The `common` and `organizations` authorities
require a configured tenant list; use `["*"]` to explicitly accept all tenants.
`ValidApplicationIds` checks `azp` when present, otherwise `appid`, never `oid`.
ID comparisons ignore case. `*` matches any ID and must be the only entry in a
configured application list. A request application list may mix IDs and `*`.
Even with `*`, an application list requires a caller claim. IdWeb does not
synthesize or rename claims.

Validation uses the managed IdWeb JWT Bearer pipeline, trying named policies in
order. HTTP 200 returns the validated token, type `Access`, scheme `Bearer` and
original claims, with repeated claims as separate entries. Claim strings are
zero-terminated UTF-8; C-string readers stop at the first embedded zero.

Authentication failures return HTTP 401 with a Bearer challenge and structured
errors, without a token or claims. Invalid inputs and unsupported constraints
return HTTP 400. Nonempty correlation IDs are preserved; otherwise one is generated.

`IdWebValidationInput.inboundPolicyOverrides` selects and modifies policies
for one request. **Only the trusted host should supply these values**:
replacement can accept tokens the configured lists would reject.

- A NULL array, zero count, or array of entirely empty entries uses all
  configured policies unchanged.
  A single entry without a label applies to every policy, including an
  implicit policy. Named entries select **only** those policies in request
  order. A label alone selects the policy without changing its restrictions.
- Each non-NULL list **replaces** the corresponding audience, tenant or
  application list. NULL inherits the configured value. Replacing audiences
  removes both `Audience` and `Audiences` from the root and selected policy
  for this request. Authority, signing keys, lifetime checks, protocol and
  audience comparison flags are unchanged.
- Unknown or duplicate labels, mixed labelled and unlabelled entries,
  empty lists, and blank or NULL list elements fail the entire request
  with HTTP 401. A rejected policy cannot fall back to an unselected policy.

For additional headers, a NULL array or zero count is ignored, NULL names are
skipped and NULL values become empty values. Later entries replace identical
names; differently cased duplicates are rejected. The adapter applies no header
syntax filter or fixed count limit. Original method and URI are optional;
a nonempty URI must be absolute. Proof-of-possession validation is unsupported.

Inputs are copied before async submission returns. Completion may occur inline;
pending operations retain their environment across reconfiguration.

The validation result exposes `authenticationScheme`, `subjectClaims`,
`subjectClaimsCount`, `errors` and `errorCount`. Always use matching IdWeb headers
and binaries. Only SDK-owned validation results may be freed with `IdWebFreeValidationResult`;
host-owned contexts supplied for OBO remain borrowed.

### OIDC metadata prefetch

After `IdWebConfigure`, call `IdWebPrefetchOpenIdConfigurationAsync` to warm
discovery documents and signing keys for all configured Bearer policies.
Keep the callback and context alive until completion and free the returned
control result with `IdWebFreeControlResult`.

`timeoutInSeconds` requests cancellation; it is not a deadline for the callback.
Zero requires all metadata to be cached. Cancellation can stop a caller waiting
for another fetch or prevent a fetch for the next authority (code `4`). Once
IdentityModel starts fetching an authority's metadata, it can finish both
discovery and signing-key retrieval even after the prefetch timeout expires.

`RequestOidcMetadataTimeout` limits each HTTP request independently, including
signing-key requests during on-demand validation. An HTTP timeout during
prefetch is a retrieval failure (code `5`). Requests require HTTPS, do not
follow redirects and can be retried once on a network failure or HTTP 408 or 503.

| `errorCode` | Meaning |
|---|---|
| 0 | All policies warmed or already cached. |
| 1 | Library not configured. |
| 2 | Metadata manager unavailable. |
| 3 | No inbound policies. |
| 4 | Metadata retrieval observed cancellation. |
| 5 | Metadata retrieval failed. |
| 6 | Invalid policy options or unexpected failure, including a timeout outside the supported timer range. |

Correct configuration for codes 1-3 or invalid policy options. For codes 4-5,
check the timeout and endpoint availability before retrying. Successful fetches
remain cached if a later authority fails.

Configure these optional settings in the selected application section.
Values in `InboundPolicies` must have valid types but do not override the
application's prefetch, HTTP timeout or cache settings.

| Setting | Behavior |
|---|---|
| `PrefetchOidcMetadata` | `true` makes `IdWebConfigure` wait for warm-up and return its result. Defaults to `false`. |
| `PrefetchOidcMetadataTimeout` | Seconds before requesting cancellation of startup prefetch (default 30, minimum 1). Explicit calls use their own argument. |
| `RequestOidcMetadataTimeout` | Timeout in seconds for each metadata HTTP request, including validation and refresh. Zero, negative or out-of-range values leave the HTTP client default unchanged. |
| `UseDistributedOidcMetadataCache` | Defaults to `false`. This host has no distributed metadata provider. Enabling it produces policy error 6 on prefetch and prevents validation. |
| `MetadataAutomaticRefreshInterval` | Distributed-cache lifetime, e.g. `"01:00:00"`. Does not change IdentityModel's in-memory refresh schedule. |

Policies with the same authority and client ID share
in-memory metadata within one configuration. Prefetch warms the configured
authority first, then the other v1, v1.1 and v2 Entra issuer metadata used by
validation. Cached keys allow offline validation while usable;
a cold cache cannot validate offline. An unknown signing key can trigger a
throttled background refresh. The triggering request may fail until the new
keys arrive. Prefetch is not a forced refresh. Reconfiguration starts a new
cache; no external metadata cache is required or used.

### Acquisition requests

Named `DownstreamApis` entries use managed `DownstreamApiOptions`, including
`AcquireTokenOptions` defaults. The shared native overrides provide scopes,
tenant, claims, request-local client credentials, region, FMI, cache refresh,
relative path, long-running OBO session key and client assertion claims.
Where supported by managed options, additional acquisition and HTTP settings
are configured on named services, not supplied through extra native request
structures.
`overrides.forceRefresh`: pass 0 to permit cached tokens or 1 to force refresh.
It always overrides the configured value and is read using the managed Boolean
property without extra integer validation. Explicit tenant/claims fields take
precedence over acquisition defaults. Native `overrides.claimsJson` is
URL-decoded once; encode literal `+` and `%`.

Header requests can omit the service name when explicit scopes are supplied.
HTTP requests require a named service with an HTTPS `BaseUrl`. A NULL scopes
pointer or zero count inherits service scopes; the count is ignored
for a NULL pointer. A supplied nonempty native array is limited to 256 entries.
Configured scope lists are not capped by the native array limit.
Application acquisition requires exactly one `resource/.default` scope.

Native input strings use runtime UTF-8 replacement decoding.
They must be NULL-terminated and remain readable until submission returns.
The native adapter imposes no per-field string-size or request/response-body-size
caps; managed SDK, HTTP-client and allocation limits still apply.
Acquisition and downstream calls use managed SDK/HTTP-client timeout behavior,
without an additional native deadline.

The named service's `RequestAppToken` selects application (`true`) or user
(`false`) acquisition. It defaults to `false`, including when no service name
is supplied. Application acquisition requires a named service with
`RequestAppToken: true`; supplying or omitting a subject token does not change
the selected flow. A user flow requires a user assertion or an existing
long-running OBO session and never falls back to an application token.
HTTP services with no effective scopes are anonymous and do not acquire a token.

Unless qualified otherwise, the request fields below belong to `input.overrides`.

| Scenario | Configuration or request setting |
|---|---|
| OBO | Supply an authenticated caller's compact JWT in `IdWebValidationResult.subjectToken`. Independently supply `overrides.signedClientAssertion` when the middle tier authenticates with a caller-signed client assertion. |
| Long-running OBO | Start with a user assertion and `longRunningWebApiSessionKey`; `"AllocateForMe"` generates a key. Resume using the returned key without an assertion. |
| Pure managed identity with mTLS PoP | Configure the named service's `ProtocolScheme: "MTLS_POP"` and `AcquireTokenOptions.ManagedIdentity`; set `UserAssignedClientId` for a user-assigned identity. Requires an IMDS v2-capable Azure VM/VMSS. |
| Request-local client | Set `managedIdentityClientId` and exactly one of `managedIdentityBase64encodedCertificate` (base64 private-key container) or `signedClientAssertion`; optional `azureRegion`. |
| Assertion FMI | JSON defaults use `ExtraParameters.IDWEB_FMI_PATH_FOR_CLIENT_ASSERTION`. `fmiPath` separately selects the acquired token's path. |

Allocate long-running OBO sessions with a header acquisition, which returns the
generated key. HTTP calls can reuse an existing key but reject automatic session
allocation because their result structure cannot return it.

### Credentials and caching

`ClientCredentials` uses ordered managed `CredentialDescription` entries.
Supported sources include `ClientSecret`, `Path`, `Base64Encoded`,
`StoreWithThumbprint`, `StoreWithSubjectName`, `StoreWithDistinguishedName`,
`KeyVault`, `SignedAssertionFromManagedIdentity` and `SignedAssertionFilePath`.
The managed loader selects a loadable credential; this does not promise retry
with another credential after endpoint rejection.

`CustomSignedAssertion` provider availability:

| Provider | Settings |
|---|---|
| `NativePerRequestClientAssertion` | Supply `overrides.signedClientAssertion` on every acquisition. |
| `OidcIdpSignedAssertion` | Unavailable; the managed `AddOidcFic` provider is not registered. |

Assertions require a signed, non-encrypted compact JWT with future `exp`.
Per-request assertions must match the selected client ID, are copied before
async return and are rechecked before use. The identity provider validates
signatures. The host owns renewal; assertion rotation alone does not bypass the
access-token cache. Certificate loading is lazy and follows managed ownership.

Root `KeyAttestation.Enabled: true` registers the
managed key-attestation provider; its OS, Credential Guard and environment
requirements still apply.

Only process-local caching is configured. Optional root `TokenCache.Memory`
settings bind to the managed cache options:

```json
{
  "TokenCache": {
    "Memory": {
      "AbsoluteExpirationRelativeToNow": "14.00:00:00",
      "SizeLimit": 536870912,
      "CompactionPercentage": 0.05,
      "ExpirationScanFrequency": "00:01:00"
    }
  }
}
```

`SizeLimit` is measured in serialized-cache bytes; zero prevents retention.
The four settings above plus `TrackLinkedCacheEntries` and `TrackStatistics` are
bound explicitly; runtime-only cache properties are not configuration inputs.
These settings do not configure MSAL's managed-identity cache. There are no
native cache callbacks, distributed-cache providers, account-removal exports
or raw refresh-token import/export.

### PoP, mTLS and downstream HTTP

| Mode | Selection and ownership |
|---|---|
| Bearer | Default token/header mode; omit `ProtocolScheme` or set it to `Bearer`. |
| mTLS-bound token | Configure `ProtocolScheme = "MTLS_POP"` on the named service for application headers or HTTP. Requires an actual bound token and usable private-key certificate; no ordinary HTTP fallback. |
| Certificate-only mTLS / signed HTTP PoP | Not exposed by this native facade. |

The native request ABI does not expose per-request protocol or PoP signing
settings.

For example, reuse the selected application's certificate credential with a
named application-token service:

```json
{
  "DownstreamApis": {
    "BoundApi": {
      "BaseUrl": "https://<api-host>/",
      "Scopes": ["api://<resource-id>/.default"],
      "RequestAppToken": true,
      "ProtocolScheme": "MTLS_POP"
    }
  }
}
```

Call the existing header or downstream exports with `"BoundApi"`; synchronous
and asynchronous forms use the same acquisition path. Protocol selection is
case-insensitive. mTLS PoP does not support user/OBO or anonymous acquisition.
A caller-supplied signed assertion alone cannot supply its binding certificate.
Request-local certificate overrides remain supported.

Certificate credentials, pure managed identity (`AcquireTokenOptions.ManagedIdentity`)
and federated `SignedAssertionFromManagedIdentity` credentials use the managed
IdWeb/MSAL binding implementation. Managed identity and federation need the
corresponding Azure identity/IMDS environment; local certificate configuration
does not simulate those flows. Do not set confidential-client overrides on a
pure managed-identity request.

Windows `MTLS_POP` header results return a duplicated `PCCERT_CONTEXT`.
It outlives the result and must be freed independently with
`CertFreeCertificateContext` after TLS use. Other platforms return no native
certificate context; use downstream exports for SDK-owned mTLS HTTP.
For native-owned HTTP on Windows, present that same certificate during TLS and
send the returned Authorization header; the header alone is insufficient.
For Azure Key Vault, also configure the named service's
`ExtraHeaderParameters: { "x-ms-tokenboundauth": "true" }` to request certificate
presentation. Native-owned HTTP callers must add that header themselves.
Certificate credentials can also use managed `UseBoundCredential` to authenticate
at the token endpoint while acquiring a Bearer token.

HTTP request inputs select relative path, Accept, content type and UTF-8 text
body. Method, extra headers and query parameters are configured on the named
service. The initial destination must
remain on the configured HTTPS origin. Framework redirects can reach another
HTTPS origin and clear Authorization. Reserved request headers follow managed
IdWeb filtering; handlers retain their default cookie behavior.

Managed downstream processing handles recognized 401 claims challenges and
replays the copied request body. Use `wwwAuthenticate` to forward a claims
challenge to the caller. Set `GraphAuthentication` on a service to use IdWeb's
Graph provider. Only its allowed Graph hosts receive a token; other HTTPS hosts
are still called anonymously. Hosts own Graph JSON serialization.

Request and ordinary response bodies have no additional native-adapter size cap.
Managed mTLS buffering remains limited to 1 MiB by the managed SDK.
The native adapter borrows the managed process-wide mTLS client pool rather than
disposing it when a configuration retires. Pooled mTLS clients follow the managed
pool's eviction policy and otherwise remain until process exit. Ordinary HTTP
clients continue to use the current configuration's HTTP client factory.

OBO supports a caller-supplied signed client assertion for middle-tier
authentication independently of the inbound user assertion being exchanged.
`overrides.signedClientAssertion` authenticates the application and does not replace
`validationResult.subjectToken`; configured application credentials can also be used.

## Results, diagnostics and lifetime

Both result types expose `httpResponseStatusCode`, `correlationId`,
`errorDescription` and `wwwAuthenticate` at the top level. Header results then
contain `authorizationHeader`, `bindingCertificate`,
`longRunningWebApiSessionKey`, `metadata` and `failureDetails`. HTTP results
contain `downstreamApiResult`, the zero-terminated UTF-8 response body.
No additional typed token or HTTP diagnostics are embedded in these results.
Header `metadata` and `failureDetails` are optional diagnostic JSON; their
formats are not contractual and must not be used for programmatic decisions.
`failureDetails` is NULL on success or when unavailable.

Use `httpResponseStatusCode` for the operation outcome and `errorDescription`
for diagnostic messages. A failure status can be returned before any network
response; it does not establish that a token-endpoint or downstream HTTP
response was observed.
Both header and HTTP results expose `wwwAuthenticate` for forwarding an
acquisition challenge upstream. On an HTTP result, an acquisition challenge
takes precedence; otherwise `wwwAuthenticate` contains the downstream header.
HTTP results retain the zero-terminated UTF-8 response body when available,
including for non-2xx responses. They do not expose a response media type,
additional response metadata or a separate observed HTTP-status field.

Error descriptions, metadata and response bodies may contain sensitive data;
do not log them automatically. The process-wide log callback emits fixed facade
diagnostics and forwards managed IdWeb/MSAL/HttpClient messages with category/event
IDs. The .NET logging pipeline redacts classified values as `[Redacted]` before
callback delivery. SDK events use standard `Logging:LogLevel` configuration and
category filters (default: Information); managed PII settings still apply.
Redaction does not scrub arbitrary unclassified or preformatted text, which can
expose identifiers, URLs and provider diagnostics. Protect diagnostic output.
`IdWebLogMessageCallbackContext` contains `message` followed by `level`.
C severity names are `IdWebLogLevelTrace` through `IdWebLogLevelNone`,
with values 0 through 6.
Free every delivered log message.
Logging from within the callback can invoke it recursively; prevent unbounded
recursion. If a drain is interrupted, delivery stays closed, and reassignment is
allowed once active callbacks finish.
`IdWebUnassignLogMessageCallback()` must drain successfully before callback
code or context is released.

Keep the initialized library loaded for the process lifetime: **never call
`FreeLibrary` or `dlclose` on it**. There is no shutdown/drain export. Before
retiring host callback state, stop submissions and wait for every completion
callback to finish. Unregister logging
separately. Service or roll back the library by restarting the process with a
complete, version-matched distribution, not by hot replacement.

## Building and verification

From the repository root, using the repository-configured package sources:

```powershell
dotnet publish .\src\Microsoft.Identity.Web.NativeAOT\Microsoft.Identity.Web.NativeAOT.csproj -c Release -f net10.0 -r win-x64 -p:TargetFrameworks=net10.0
dotnet test .\tests\Microsoft.Identity.Web.NativeAOT.Tests\Microsoft.Identity.Web.NativeAOT.Tests.csproj -c Release -f net10.0 -p:TargetFrameworks=net10.0
```
