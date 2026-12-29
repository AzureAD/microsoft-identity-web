## 4.20.0

### Bug fixes
- Web APIs now enforce the default scope or role check when JWT bearer events are resolved through dependency injection (`JwtBearerOptions.EventsType`). APIs that use ACLs instead must explicitly set `AllowWebApiToBeAuthorizedByACL` to `true`. See [#4174](https://github.com/AzureAD/microsoft-identity-web/pull/4174).
- `IDownstreamApi` and `MicrosoftIdentityMessageHandler` now use the binding certificate returned by `IAuthorizationHeaderProvider2` for custom protocols, including when the certificate changes after a claims challenge. See [#4133](https://github.com/AzureAD/microsoft-identity-web/pull/4133).
- Preserve caller-supplied in-memory certificates during authentication recovery so subsequent token requests can reuse them. See [#4153](https://github.com/AzureAD/microsoft-identity-web/pull/4153).
- Return Blazor users to the original page and query string after consent instead of redirecting them to the application root. See [#4143](https://github.com/AzureAD/microsoft-identity-web/pull/4143).

### Behavior changes
- `AddMicrosoftIdentityAzureTokenCredential()` now registers `MicrosoftIdentityTokenCredential` as transient instead of scoped, so each dependency-injection resolution receives its own credential and options. Code that configures `credential.Options` in one resolution and expects another resolution in the same scope to observe that configuration must now share the instance explicitly or configure each credential. Resolving the credential from the root provider is no longer allowed when scope validation is enabled. See [#4212](https://github.com/AzureAD/microsoft-identity-web/pull/4212).
- Add `MicrosoftIdentityTokenCredential.WithOptions(AuthorizationHeaderProviderOptions)`, which returns a credential with an isolated snapshot of the acquisition options. Use a separate configured credential for each delegated, app-only, or agent identity. A credential instance that you share explicitly remains mutable, so changing its `Options` affects every client that uses it. See [#4212](https://github.com/AzureAD/microsoft-identity-web/pull/4212).
- When logging is configured, `MicrosoftIdentityTokenCredential` logs a warning if `Options.RequestAppToken` changes after the credential has acquired a token. See [Credential ownership and configuration](docs/calling-downstream-apis/azure-sdks.md#credential-ownership-and-configuration).

### Entra Sidecar
- Limit the token cache to 64 MiB and token acquisition and downstream API calls to a combined 1,000 requests per second by default. Excess requests return HTTP 429. Configure these limits with `Sidecar:TokenCacheSizeLimitBytes` and `Sidecar:TokenAcquisitionPermitLimit`. See [#4189](https://github.com/AzureAD/microsoft-identity-web/pull/4189).
- Outside Development, accept only `127.0.0.1` and `::1` as loopback callers after normalizing IPv4-mapped addresses. `/healthz` remains exempt. See [#4184](https://github.com/AzureAD/microsoft-identity-web/pull/4184).
- Add `linux/arm64` support alongside `linux/amd64` in the Azure Linux container image. See [#4188](https://github.com/AzureAD/microsoft-identity-web/pull/4188).

### Dependency updates
- Update `Microsoft.Identity.Client` and `Microsoft.Identity.Client.KeyAttestation` from 4.93.0 to 4.94.0 and `Microsoft.IdentityModel.*` from 8.23.0 to 8.25.0. See [#4086](https://github.com/AzureAD/microsoft-identity-web/pull/4086) and [#4167](https://github.com/AzureAD/microsoft-identity-web/pull/4167).
- Update `Microsoft.Bcl.Cryptography` and `System.Formats.Asn1` to 10.0.16. See [#4178](https://github.com/AzureAD/microsoft-identity-web/pull/4178) and [#4086](https://github.com/AzureAD/microsoft-identity-web/pull/4086).
- On .NET 10 only, raise the minimum versions of `Azure.Identity` to 1.21.0 and `Microsoft.Extensions.Logging.Abstractions` to 10.0.3 to avoid duplicate credential types with newer Azure SDKs. See [#4154](https://github.com/AzureAD/microsoft-identity-web/pull/4154).

### Source-only additions
- Extend the Native AOT project with configuration and logging, client credentials, on-behalf-of (OBO) flows, and mTLS proof of possession. The project does not ship as a NuGet package. See [#4159](https://github.com/AzureAD/microsoft-identity-web/pull/4159), [#4169](https://github.com/AzureAD/microsoft-identity-web/pull/4169), and [#4170](https://github.com/AzureAD/microsoft-identity-web/pull/4170).

## 4.19.0

### Bug fixes
- Honor `TokenAcquisitionOptions.ForceRefresh` when acquiring managed-identity tokens, so callers requesting a refresh do not reuse a cached token. See [#4146](https://github.com/AzureAD/microsoft-identity-web/pull/4146).
- Align OWIN home-account identifier handling with code-only and hybrid sign-in event ordering, applying redeemed identifiers to the current ticket or handing them off through request-local state. See [#4136](https://github.com/AzureAD/microsoft-identity-web/pull/4136).

### Dependency updates
- Update `Microsoft.Identity.Client` and `Microsoft.Identity.Client.KeyAttestation` from 4.90.1 to 4.93.0. Applications with direct references must use compatible versions at least as high as these minimums. See [#4163](https://github.com/AzureAD/microsoft-identity-web/pull/4163).
- Remove unused SAML and WS-Federation dependencies from the OWIN package. Applications that directly use those libraries must reference them explicitly rather than relying on IdWeb to bring them in transitively. See [#4151](https://github.com/AzureAD/microsoft-identity-web/pull/4151).

### Documentation and samples
- Block HTTP access to `appsettings.json` in the OWIN samples and document the corresponding IIS configuration and deployment migration steps. Updating the NuGet package does not apply the IIS rule to existing deployments; follow the [OWIN configuration guidance](https://github.com/AzureAD/microsoft-identity-web/blob/master/docs/frameworks/owin.md#appsettingsjson-alternative). See [#4155](https://github.com/AzureAD/microsoft-identity-web/pull/4155).

### Source-only additions
- Add the initial Native AOT project and API layer. The project is not packable and does not add a Native AOT NuGet package to this release. See [#4150](https://github.com/AzureAD/microsoft-identity-web/pull/4150).

## 4.18.0

### New features
- Add `IAuthenticationRetryPolicy` and `AuthenticationRetryContext` so applications can customize retry decisions for token acquisition and mTLS requests, including service-specific certificate failures. See [#4129](https://github.com/AzureAD/microsoft-identity-web/pull/4129).

## 4.17.0

### New features
- Add an `AddMicrosoftIdentityMessageHandler(IConfiguration)` overload so callers can bind authentication options directly from a configuration section without supplying a redundant section name. The existing overload remains supported. See [#4124](https://github.com/AzureAD/microsoft-identity-web/pull/4124).

### Bug fixes
- Allow built-in managed-identity, assertion-file, and OIDC federated credentials to recover after a failed load instead of being permanently skipped. Explicit skip settings and successful credential and token caching are preserved. See [#4100](https://github.com/AzureAD/microsoft-identity-web/pull/4100).
- Isolate mutable token-acquisition request options so request-specific parameters do not modify shared Downstream API, authorization-header, FIC, or Graph configuration. Preserve custom Graph option cloning and long-running session-key output. See [#4013](https://github.com/AzureAD/microsoft-identity-web/pull/4013).

### Dependencies updates
- Raise the .NET 10 ASP.NET Core authentication and Data Protection dependency minimums to 10.0.13. See [#4107](https://github.com/AzureAD/microsoft-identity-web/pull/4107).

## 4.16.1

### Security fixes
- Security fixes and general reliability improvements. See [#4090](https://github.com/AzureAD/microsoft-identity-web/pull/4090).

## 4.16.0

### New features
- Add OpenTelemetry enrichment for FIC app-token acquisition and assertion warm-up through `TokenAcquisitionExtensionOptions.DefaultAppTokenOtelTagsEnricher`, `ClientAssertionCredentialSourceLoaderParameters`, and `IClientAssertionEnrichmentOptions`. Per-request enrichment takes precedence and now flows through credential warm-up and assertion-cache hits; OIDC claims challenges are also forwarded to avoid reusing unsuitable cached assertions. See [#4072](https://github.com/AzureAD/microsoft-identity-web/pull/4072).

### Dependencies updates
- Update `Microsoft.Identity.Client` and `Microsoft.Identity.Client.KeyAttestation` to 4.90.1, Wilson `Microsoft.IdentityModel.*` to 8.23.0, and OWIN `Microsoft.IdentityModel.*` to 5.7.2. Applications with direct MSAL references must use at least 4.90.1 to avoid package-downgrade errors. See [#4074](https://github.com/AzureAD/microsoft-identity-web/pull/4074).

## 4.15.0

### Federated credentials and proof of possession
- Federated credential token exchange now derives its audience and scope from the authority host, enabling sovereign and private cloud scenarios without requiring application code for the common case. Explicit metadata overrides remain supported. See [#3994](https://github.com/AzureAD/microsoft-identity-web/pull/3994).
- The Entra Sidecar `/Validate` endpoint now accepts Signed HTTP Request proof-of-possession tokens for app-only client-credential flows. Existing bearer-token validation remains unchanged. See [#4008](https://github.com/AzureAD/microsoft-identity-web/pull/4008).
- Credential Guard key attestation is now provided by the optional `Microsoft.Identity.Web.KeyAttestation` package. Applications that require attestation install the package and register `AddMicrosoftIdentityWebKeyAttestation()`; other applications no longer receive its native dependencies. See [#4004](https://github.com/AzureAD/microsoft-identity-web/pull/4004).

### Authentication and token acquisition
- EasyAuth `GetAuthenticationResultForAppAsync` now uses client-credential acquisition and returns an app-only authentication result instead of the provider token associated with the signed-in user. See [#4015](https://github.com/AzureAD/microsoft-identity-web/pull/4015).
- Graph v4 credentials are attached only to absolute HTTPS destinations matching the configured client origin, including after request customization. Custom Graph proxies remain supported through the client's absolute HTTPS base URL. See [#4012](https://github.com/AzureAD/microsoft-identity-web/pull/4012).

### Authorization and request validation
- OWIN web APIs require bearer tokens to contain a recognized scope or role claim with a non-whitespace value. Applications using ACL-based authorization must set `AllowWebApiToBeAuthorizedByACL` to `true`. See [#4006](https://github.com/AzureAD/microsoft-identity-web/pull/4006) and [#4009](https://github.com/AzureAD/microsoft-identity-web/pull/4009).
- Authorization fails when an explicitly configured scope or app-permission key is missing. Applications must provide the referenced configuration value or remove the explicit requirement. See [#4010](https://github.com/AzureAD/microsoft-identity-web/pull/4010).
- Local redirect paths containing control characters are rejected. See [#4028](https://github.com/AzureAD/microsoft-identity-web/pull/4028).

### Entra Sidecar reliability and validation
- Requests with a selected `AgentUserId` that is empty, malformed, or the empty GUID now return HTTP 400. Callers can provide a non-empty GUID or omit the user ID. See [#4011](https://github.com/AzureAD/microsoft-identity-web/pull/4011).
- Outside Development, startup rejects automatic forwarded-header processing when `ForwardedHeaders_Enabled` is `true`. See [#4018](https://github.com/AzureAD/microsoft-identity-web/pull/4018).
- Outside Development, non-local `Host` headers are rejected on all endpoints except `/healthz`. Supported local hosts are `localhost`, `127.0.0.1`, and `[::1]`. See [#4023](https://github.com/AzureAD/microsoft-identity-web/pull/4023).
- Windows container startup now uses the built-in `ContainerUser` account, and ACL authorization defaults are correctly applied to named bearer options. See [#4042](https://github.com/AzureAD/microsoft-identity-web/pull/4042).

### Dependency updates
- Update `Microsoft.Identity.Client` and `Microsoft.Identity.Client.KeyAttestation` from 4.87.0 to 4.90.0. See [#4003](https://github.com/AzureAD/microsoft-identity-web/pull/4003), [#3994](https://github.com/AzureAD/microsoft-identity-web/pull/3994), and [#4052](https://github.com/AzureAD/microsoft-identity-web/pull/4052).
- Update `Microsoft.Identity.Abstractions` from 12.6.0 to 12.7.0. See [#4020](https://github.com/AzureAD/microsoft-identity-web/pull/4020) and [#3994](https://github.com/AzureAD/microsoft-identity-web/pull/3994).

## 4.14.2

### Dependencies updates
- Bump the `Microsoft.IdentityModel.*` (Wilson) version to 8.22.0. See [#3986](https://github.com/AzureAD/microsoft-identity-web/pull/3986).
- Fix the net8.0 crypto floor to use the patched `System.Security.Cryptography.Xml` 8.0.4 (and its `System.Security.Cryptography.Pkcs` 8.0.1 dependency) instead of over-bumping to the 9.0.18 servicing line (CVE-2026-47302, -47304, -50525, -50648). net9.0 (9.0.18) and net10.0 (10.0.10) are unchanged. See [#3989](https://github.com/AzureAD/microsoft-identity-web/pull/3989).

## 4.14.1

### Dependencies updates
- Bump the `Microsoft.IdentityModel.*` (Wilson) floor to 8.21.0 to resolve an `IDX00001` version-mismatch that surfaced when a downstream app (for example MISE) resolves Wilson 8.21.0 while Id.Web floored it at 8.20.0. No API changes. See [#3984](https://github.com/AzureAD/microsoft-identity-web/pull/3984).

## 4.14.0

### New features
- Add `MicrosoftIdentityOptions.PartitionAppTokenCacheByAudience` to partition the app token cache by resource/audience. See [#3979](https://github.com/AzureAD/microsoft-identity-web/pull/3979).
- Expose MSAL's background token-refresh callback through Id.Web via `TokenAcquisitionExtensionOptions.OnBackgroundTokenRefreshCompleted`. See [#3973](https://github.com/AzureAD/microsoft-identity-web/pull/3973).
- Add `MicrosoftIdentityOptions.UseFastUnboundedCache`; stop short-circuiting the in-memory token cache serialization provider. See [#3970](https://github.com/AzureAD/microsoft-identity-web/pull/3970).
- OIDC FIC (`Microsoft.Identity.Web.OidcFIC`) now supports mTLS token binding. `OidcIdpSignedAssertionProvider` reports `SupportsTokenBinding = true` and implements `GetSignedAssertionWithBindingAsync`, propagating the exact binding certificate returned by the inner token acquisition together with the OIDC assertion (as a `ClientSignedAssertion`) — no separate binding-certificate credential is configured. This enables two flows: a final `mtls_pop` token (`AuthorizationHeaderProviderOptions.ProtocolScheme = "MTLS_POP"`) and a final `Bearer` token whose client assertion is `jwt-pop` over mTLS (`UseBoundCredential = true` on the outer OIDC `CustomSignedAssertion` credential). It composes with an inner application using `SignedAssertionFromManagedIdentity` (three-leg MSI → OIDC → final flow). Tracked in [#3851](https://github.com/AzureAD/microsoft-identity-web/issues/3851).

### Bug fixes
- Token binding: the confidential-client application (CCA) cache key now distinguishes a bound credential (`UseBoundCredential = true`) — for both signed-assertion and certificate credentials — from its otherwise-identical unbound equivalent, so the two configurations no longer collide on the same cached CCA. The certificate-error retry path for app tokens now invalidates the cache entry for the actual request mode (bearer vs mTLS PoP) instead of always the bearer key.
- Forward the OpenTelemetry tags enricher onto the inner FIC client-assertion leg (AB#3696484). See [#3968](https://github.com/AzureAD/microsoft-identity-web/pull/3968).

### Dependencies updates
- Bump `Microsoft.Identity.Client` to 4.87.0. See [#3975](https://github.com/AzureAD/microsoft-identity-web/pull/3975).
- Bump `Microsoft.Identity.Abstractions` to 12.6.0. See [#3976](https://github.com/AzureAD/microsoft-identity-web/pull/3976).
- Bump `System.Security.Cryptography.Xml` / `System.Security.Cryptography.Pkcs` to patched versions (CVE-2026-47302, -47304, -50525, -50648). See [#3964](https://github.com/AzureAD/microsoft-identity-web/pull/3964).
- Bump the notsecurity group with 1 update. See [#3965](https://github.com/AzureAD/microsoft-identity-web/pull/3965).

## 4.13.2

### New features
- `DownstreamApi` now honors the new `AuthorizationHeaderProviderOptions.OnBeforeAuthHeaderCreation` and `OnAfterAuthHeaderCreation` hooks (`Microsoft.Identity.Abstractions` 12.5.0). `OnBeforeAuthHeaderCreation` runs before the header is created — use it to shape the request that request-binding protocols (SignedHttpRequest `q`/`h`/`b`) sign — and `OnAfterAuthHeaderCreation` runs after the header is set, to observe or adjust the finalized request. See [#3942](https://github.com/AzureAD/microsoft-identity-web/pull/3942).

### Dependencies updates
- Bump `Microsoft.Identity.Abstractions` from 12.4.0 to 12.5.0 (adds the `OnBeforeAuthHeaderCreation` / `OnAfterAuthHeaderCreation` request hooks). See [#3947](https://github.com/AzureAD/microsoft-identity-web/pull/3947).

### Fundamentals
- `BaseAuthorizationHeaderProvider` and `DefaultAuthorizationHeaderProvider` declare `IAuthorizationHeaderProvider2` only, since it already extends `IAuthorizationHeaderProvider`. See [#3942](https://github.com/AzureAD/microsoft-identity-web/pull/3942).

## 4.13.1

### Bug fixes
- `DownstreamApi`: restored `CustomizeHttpRequestMessage` to its documented timing — it runs after the authorization header (including the `Authorization` header) is set, just before the request is sent. [#3902](https://github.com/AzureAD/microsoft-identity-web/pull/3902) had moved it before header creation (to flow the finalized request for request-binding), which regressed callers that read the header in the callback — they saw `null`. See [#3943](https://github.com/AzureAD/microsoft-identity-web/pull/3943).

## 4.13.0

### New features
- Add `GetAuthorizationHeaderProvider2()` extension methods to the OWIN `ApiController` and `ControllerBase`, so OWIN apps can resolve `IAuthorizationHeaderProvider2` (metadata-returning header creation). See [#3928](https://github.com/AzureAD/microsoft-identity-web/pull/3928).

### Bug fixes
- Register `IAuthorizationHeaderProvider2` in the DI container (both the singleton and scoped registrations) as the same instance already registered for `IAuthorizationHeaderProvider`, so consumers can resolve the v2 interface. See [#3927](https://github.com/AzureAD/microsoft-identity-web/pull/3927).

### Dependencies updates
- Bump `Microsoft.Identity.Client` (MSAL.NET) and `Microsoft.Identity.Client.KeyAttestation` from 4.85.2 to 4.86.0. See [#3931](https://github.com/AzureAD/microsoft-identity-web/pull/3931).

## 4.12.3

### Bug fixes
- Apply reserved-header handling on the request-clone path used for challenge retries and mTLS PoP, consistently with `ExtraHeaderParameters`, and broaden the reserved `X-MS-TOKEN-` prefix to cover the whole `X-MS-TOKEN-*` family rather than only `X-MS-TOKEN-AAD-*`.

## 4.12.2

### Bug fixes
- Make the `Microsoft.Identity.Client.KeyAttestation` dependency conditional on modern .NET (`.NETCoreApp`) targets. It transitively pulls the native-only `Microsoft.Azure.Security.KeyGuardAttestation` package, which ships no .NET Framework/netstandard-compatible assets and broke NuGet restore for .NET Framework (packages.config) projects. `Microsoft.Identity.Web.Certificateless` now multi-targets, and .NET Framework consumers use the `netstandard2.0` asset without this dependency. See [#3894](https://github.com/AzureAD/microsoft-identity-web/issues/3894).

## 4.12.1

### Bug fixes
- Preserve `ManagedIdentity` when converting `AcquireTokenOptions` to `TokenAcquisitionOptions` in `TokenAcquirer`. Previously the `ITokenAcquirer.GetTokenForAppAsync` / `GetTokenForUserAsync` paths silently dropped `ManagedIdentity` and fell back to the confidential-client path, breaking managed-identity mTLS PoP (e.g. MISE Native). See [#3914](https://github.com/AzureAD/microsoft-identity-web/pull/3914).

### Behavior changes
- **Sidecar: outbound HTTP redirects suppressed by default.** The sidecar no longer follows outbound HTTP redirects; a new opt-in `Sidecar:AllowOutboundRedirects` flag (default `false`) restores the previous behavior. See [#3906](https://github.com/AzureAD/microsoft-identity-web/pull/3906).
- **Sidecar: per-request isolation of downstream API options.** Downstream API options resolved from the singleton `IOptionsMonitor` are now cloned per request (including fresh `ExtraParameters` / `ExtraHeaderParameters` / `ExtraQueryParameters` dictionaries), preventing request-scoped values from leaking across requests or racing under concurrency. See [#3919](https://github.com/AzureAD/microsoft-identity-web/pull/3919).

### Fundamentals
- Build the solution in the PR pipeline before running tests. See [#3911](https://github.com/AzureAD/microsoft-identity-web/pull/3911).
- Restore OWIN 5.7.1 packages from the internal IDDP feed in the PR pipeline. See [#3912](https://github.com/AzureAD/microsoft-identity-web/pull/3912).
- Run the PR pipeline on the Wilson pool so integration/E2E tests can access the lab KeyVault. See [#3913](https://github.com/AzureAD/microsoft-identity-web/pull/3913).

## 4.12.0

### New features
- Implement `IAuthorizationHeaderProvider2` (from `Microsoft.Identity.Abstractions` 12.3.0) on `DefaultAuthorizationHeaderProvider` and the public `BaseAuthorizationHeaderProvider`, consolidating all header-creation paths through a single `BuildHeaderInformationAsync` engine and propagating `TokenAcquisitionMetadata` / `AdditionalResponseParameters` onto `AuthorizationHeaderInformation`. `DownstreamApi` and `MicrosoftIdentityMessageHandler` now prefer `IAuthorizationHeaderProvider2` for mTLS PoP. See [#3899](https://github.com/AzureAD/microsoft-identity-web/pull/3899).

### Bug fixes
- Flow the finalized `DownstreamApi` request (headers, query parameters, content, and customizations) to the authorization header provider before the header is created, so request-binding (mTLS PoP / SHR) providers sign the same request state that is sent on the wire. The `Authorization` header is still added after signing. See [#3902](https://github.com/AzureAD/microsoft-identity-web/pull/3902).

### Behavior changes
- **Sidecar: loopback-only access.** Sidecar endpoints are now restricted to loopback callers. See [#3897](https://github.com/AzureAD/microsoft-identity-web/pull/3897).

### Dependencies updates
- Update `Microsoft.Identity.Abstractions` to 12.4.0 and populate the new `TokenAcquisitionMetadata.ExpiresOn` property from MSAL's `AuthenticationResult.ExpiresOn`. See [#3905](https://github.com/AzureAD/microsoft-identity-web/pull/3905).
- Update `Microsoft.Identity.Abstractions` to 12.3.0. See [#3899](https://github.com/AzureAD/microsoft-identity-web/pull/3899).
- Bump `Microsoft.Identity.Client` (MSAL.NET) and `Microsoft.Identity.Client.KeyAttestation` from 4.85.1 to 4.85.2. See [#3896](https://github.com/AzureAD/microsoft-identity-web/pull/3896).
- Upgrade `Microsoft.IdentityModel.Protocols.WsFederation` from 5.5.0 to 5.7.1 for OWIN. See [#3900](https://github.com/AzureAD/microsoft-identity-web/pull/3900).

### Fundamentals
- Post-release housekeeping: move unshipped Public API entries to `PublicAPI.Shipped.txt` for `Microsoft.Identity.Web.TokenAcquisition`. See [#3907](https://github.com/AzureAD/microsoft-identity-web/pull/3907).
- Remove the unused `ConfidentialClientKeyVaultUri` test constant (LabVaultAccessCert cleanup). See [#3898](https://github.com/AzureAD/microsoft-identity-web/pull/3898).
- Use the Microsoft-hosted `windows-2022` pool for the PR pipeline. See [#3908](https://github.com/AzureAD/microsoft-identity-web/pull/3908).

## 4.11.0

### New features
- Add certificate-bound bearer token support: honoring `CredentialDescription.UseBoundCredential` sends the certificate over mTLS so the resulting bearer access token is bound to the certificate. See [#3835](https://github.com/AzureAD/microsoft-identity-web/pull/3835).
- Add mTLS proof-of-possession support for managed identity and federated-identity-credential-with-managed-identity flows. See [#3839](https://github.com/AzureAD/microsoft-identity-web/pull/3839).
- Add mTLS authentication-only support to `MicrosoftIdentityMessageHandler`, including mTLS HTTP client factory, credentials provider, and logger wiring. See [#3815](https://github.com/AzureAD/microsoft-identity-web/pull/3815).
- Surface MSAL token acquisition metadata (`AuthenticationResultMetadata`) and exception details on `AcquireTokenResult`, including cache source, token endpoint, durations, and region details. See [#3856](https://github.com/AzureAD/microsoft-identity-web/pull/3856).
- Flow the outgoing `HttpRequestMessage` through `AcquireTokenOptions` to request-aware authorization header providers. See [#3876](https://github.com/AzureAD/microsoft-identity-web/pull/3876).

### Bug fixes
- Include `isTokenBinding` in the confidential client application cache key to prevent bearer/PoP token collisions. See [#3867](https://github.com/AzureAD/microsoft-identity-web/pull/3867).

### Behavior changes
- **Authority vs `Instance`/`TenantId` conflict check reverted.** The `InvalidOperationException` thrown when mixing `Authority` with `Instance`/`TenantId` (added in 4.10.0) has been removed, restoring the previous precedence behavior. See [#3888](https://github.com/AzureAD/microsoft-identity-web/pull/3888).
- **OpenID Connect diagnostics require Development.** Enabling OpenID Connect middleware diagnostics outside the Development environment now throws, preventing protocol messages, tokens, and PII from being logged in non-Development environments. See [#3850](https://github.com/AzureAD/microsoft-identity-web/pull/3850).
- **Sidecar: agent identity parameters gated behind `AllowOverrides`.** `AgentIdentity`, `AgentUsername`, and `AgentUserId` query-string parameters are now ignored on routes where overrides are disabled, with a warning log emitted. See [#3871](https://github.com/AzureAD/microsoft-identity-web/pull/3871).

### Dependencies updates
- Update `Microsoft.Identity.Client` (MSAL.NET) to 4.85.1. See [#3889](https://github.com/AzureAD/microsoft-identity-web/pull/3889).
- Update `Microsoft.Identity.Abstractions` to 12.2.0 and MSAL.NET to 4.85.0. See [#3881](https://github.com/AzureAD/microsoft-identity-web/pull/3881).
- Bump `Microsoft.IdentityModel.*` from 8.18.0 to 8.19.1. See [#3879](https://github.com/AzureAD/microsoft-identity-web/pull/3879).
- Bump `System.Formats.Asn1` base version to 10.0.2. See [#3875](https://github.com/AzureAD/microsoft-identity-web/pull/3875).
- Upgrade the Microsoft.Identity.Web Sidecar to .NET 10 (LTS). See [#3841](https://github.com/AzureAD/microsoft-identity-web/pull/3841).
- Bump `vitest`, `esbuild`, `tsx`, and `js-yaml` in the SidecarAdapter TypeScript test app. See [#3836](https://github.com/AzureAD/microsoft-identity-web/pull/3836), [#3859](https://github.com/AzureAD/microsoft-identity-web/pull/3859), [#3862](https://github.com/AzureAD/microsoft-identity-web/pull/3862).

### Documentation
- Add mTLS PoP design guidance for Managed Identity, Federated Identity Credentials, and bearer tokens with bound credentials. See [#3832](https://github.com/AzureAD/microsoft-identity-web/pull/3832), [#3833](https://github.com/AzureAD/microsoft-identity-web/pull/3833).
- Move authority configuration docs into the `docs/authority-configuration/` subfolder. See [#3885](https://github.com/AzureAD/microsoft-identity-web/pull/3885).

## 4.10.0

### New features
- Add `WithExtraBodyParameters` fluent API for attaching extra body parameters to token acquisition requests. See [#3819](https://github.com/AzureAD/microsoft-identity-web/pull/3819).
- Add `IConfidentialClientApplicationProvider` extensibility interface and `CachePartitionKey` support for silent token acquisition. See [#3822](https://github.com/AzureAD/microsoft-identity-web/pull/3822).

### Bug fixes
- Redirect URI sanitization in authorization scenarios; centralize redirect URI validation in a shared helper. See [#3825](https://github.com/AzureAD/microsoft-identity-web/pull/3825).
- Reject dSTS-shaped `Authority` values with a clearer exception, steering users to use `Instance` + `TenantId` instead. See [#3805](https://github.com/AzureAD/microsoft-identity-web/pull/3805).
- Improve regex handling and adding length/timeout safeguards for SameSite User Agent. See [#3811](https://github.com/AzureAD/microsoft-identity-web/pull/3811).

### Behavior changes
- **B2C OpenID Connect event handler: LRU cache for issuer address.** Issuer address lookups in the B2C OIDC event handler are now cached with an LRU cache, improving performance for repeated lookups. See [#3821](https://github.com/AzureAD/microsoft-identity-web/pull/3821).
- **MSAL logs are now emitted as structured logs.** `TokenAcquisition` and `ManagedIdentityClientAssertion` now route MSAL's internal logging through `IdentityLoggerAdapter` (the `IIdentityLogger` overload) instead of the legacy `LogCallback`, so MSAL log entries flow through `ILogger` with their original log level instead of being flattened into a single unstructured message. See [#3820](https://github.com/AzureAD/microsoft-identity-web/issues/3820).

### Dependencies updates
- Update MSAL.NET to 4.84.1. See [#3822](https://github.com/AzureAD/microsoft-identity-web/pull/3822).
- Pin `Microsoft.Kiota.Abstractions` to 1.22.0 for GraphServiceClient. See [#3817](https://github.com/AzureAD/microsoft-identity-web/pull/3817).
- Bump `uuid` and `@azure/msal-node` in SidecarAdapter TypeScript test app. See [#3826](https://github.com/AzureAD/microsoft-identity-web/pull/3826).
- Bump `qs` in SidecarAdapter TypeScript test app. See [#3829](https://github.com/AzureAD/microsoft-identity-web/pull/3829).

### Documentation
- Added comprehensive authority configuration documentation, covering Azure AD, B2C, and CIAM scenarios with migration examples and FAQ. Updated to reflect that mixing `Authority` with `Instance`/`TenantId` now throws `InvalidOperationException` (PR #3873). See [#3613](https://github.com/AzureAD/microsoft-identity-web/issues/3613).

## 4.9.0

### New features
- **Sidecar: per-route override gating.** New `Sidecar:AllowOverrides` configuration section provides explicit, per-route control over whether `optionsOverride.*` query-string parameters are honored. Authenticated routes default to allowing overrides (preserving existing behavior); unauthenticated routes default to rejecting them. `optionsOverride.BaseUrl` is unconditionally rejected on all routes as a hardening measure. See [#3794](https://github.com/AzureAD/microsoft-identity-web/pull/3794).

### Bug fixes
- Fix `AccountController.Challenge` redirect URI validation to reject percent-encoded protocol-relative bypasses (`%2F%2F`, `%5C%2F`, etc.) that could be decoded by misconfigured reverse proxies. See [#3792](https://github.com/AzureAD/microsoft-identity-web/pull/3792).

### Behavior changes
- **DownstreamApi: reserved header filtering.** Headers supplied via `DownstreamApiOptions.ExtraHeaderParameters` whose names match reserved HTTP headers (`Authorization`, `Host`, `Content-Length`, `Proxy-Authorization`, `Sec-*`, `Proxy-*`, etc.) or duplicate a header the library already set are now silently skipped. A warning-level log entry (`ReservedHeaderIgnored` / `DuplicateHeaderIgnored`) is emitted so operators can spot misconfigurations. No exception is thrown. See [#3793](https://github.com/AzureAD/microsoft-identity-web/pull/3793).

### Dependencies updates
- **Update Azure.Identity 1.11.4 → 1.17.2 and establish Microsoft.Extensions.\* 8.0.x minimum on older TFMs.** Azure.Identity 1.17.2 (sovereign-cloud fixes) pulls in Azure.Core 1.50.0, which introduces a transitive dependency on `Microsoft.Extensions.DependencyInjection.Abstractions` 8.0.2 on non-framework-coupled TFMs (net462, net472, netstandard2.0). This caused a `CS0433` type collision with the previously-pinned `Microsoft.Extensions.DependencyInjection` 2.1.0. The entire `Microsoft.Extensions.*` stack on these older TFMs has been bumped to 8.x for consistency. **If your application targets net462, net472, or netstandard2.0**, your resolved `Microsoft.Extensions.*` versions will increase (e.g., `Extensions.Http` 3.1.3 → 8.0.0, `Extensions.DependencyInjection` 2.1.0 → 8.0.0, `Extensions.Caching.Memory` 2.1.0/6.0.2 → 8.0.1). Applications already targeting net8.0+ are unaffected. See [#3787](https://github.com/AzureAD/microsoft-identity-web/pull/3787).
- Bump `System.Text.Json` 8.0.5 → 8.0.6 (CVE-2024-43485). See [#3787](https://github.com/AzureAD/microsoft-identity-web/pull/3787).
- Bump `Microsoft.AspNetCore.DataProtection` to 10.0.7 for CVE fix on net10.0. See [#3796](https://github.com/AzureAD/microsoft-identity-web/pull/3796).
- Bump `OpenTelemetry.Exporter.OpenTelemetryProtocol` 1.14.0 → 1.15.3. See [#3788](https://github.com/AzureAD/microsoft-identity-web/pull/3788).

## 4.8.0

### New features
- Add support for mTLS authentication-only mode for `DownstreamApi`. When protocol is set to MTLS, the configured certificate is attached to the request without an authorization header. See [#3747](https://github.com/AzureAD/microsoft-identity-web/pull/3747).
- Add token binding support to `MicrosoftIdentityMessageHandler`. See [#3743](https://github.com/AzureAD/microsoft-identity-web/pull/3743).

### Bug fixes
- Fix race condition in `MergedOptions` causing sporadic "No ClientId was specified" errors under concurrent `GraphServiceClient` usage. See [#3760](https://github.com/AzureAD/microsoft-identity-web/pull/3760).
- Fix `CredentialsProvider` DI lifetime mismatch causing startup crash in Development mode when using `AddMicrosoftIdentityWebApi()`. See [#3783](https://github.com/AzureAD/microsoft-identity-web/pull/3783).

### Behavior changes
- **`/MicrosoftIdentity/Account/Challenge` — redirect URI validation.** The `redirectUri` query-string parameter is now validated. Accepted values:
  - Local paths (e.g. `/home`, `/counter?tab=1`) — unchanged behavior.
  - Same-origin absolute URLs (matching scheme, host, and effective port of the current request). These are coerced to their path-and-query before being stored in `AuthenticationProperties.RedirectUri`. This preserves the canonical `[AuthorizeForScopes]` / `MsalUiRequiredException` step-up consent flow, which goes through `MicrosoftIdentityConsentAndConditionalAccessHandler.ChallengeUser()` and passes `NavigationManager.Uri` (always absolute) for Blazor Server, or an absolute request URL for Razor Pages / MVC.
  - Any other value (external host, different scheme, different port, protocol-relative `//host`, empty, or `null`) falls back to `~/`.
  - **UX note:** URL fragments (`#section`) are dropped when a same-origin absolute URL is coerced. If a Blazor Server page depends on a fragment being preserved across step-up consent, pass a relative path explicitly rather than relying on `NavigationManager.Uri`.
  - **Reverse-proxy deployments:** apps behind a reverse proxy (Azure App Service, Container Apps, AKS ingress, nginx, etc.) should configure `app.UseForwardedHeaders(new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost })` before `UseAuthentication()`. Without it, `Request.Scheme` / `Request.Host` reflect the internal container/pod hostname, the same-origin check fails for the external `NavigationManager.Uri`, and step-up lands the user on `/` rather than the original page.

- **Blazor `MapGroup(...).MapLoginAndLogout()` — `/logout` endpoint.** The generated `POST /logout` endpoint now (a) requires authentication (`RequireAuthorization()`) and (b) requires an antiforgery token (the previous `DisableAntiforgery()` opt-out has been removed). UX and integration implications:
  - Forms rendered by `SignOutLink` / `LogInOrOut` already include the antiforgery token and continue to work without code changes.
  - Custom clients that `fetch`/`XMLHttpRequest` to `/logout` must now include the antiforgery token. Obtain it via `IAntiforgery.GetAndStoreTokens(context).RequestToken` and send it in the request header configured by `AddAntiforgery(options => options.HeaderName = "...")` (default `RequestVerificationToken`) or as the configured form field.
  - The `ReturnUrl` form value is now treated as strictly local: any non-local value (absolute URL, protocol-relative, `/\host`, etc.) is coerced to `/`. Apps that previously passed an absolute URL should switch to a relative path.
  - **Edge case:** a user whose authentication cookie has already expired and who then clicks the logout button will be redirected to the login page (because of `RequireAuthorization()`) rather than seeing a silent no-op. This is a minor change from previous behavior; the happy path (authenticated user clicking logout) is unchanged.
  - **Blazor WebAssembly clients are unaffected.** WASM apps sign out through `Microsoft.Authentication.WebAssembly.Msal` / the `/authentication/logout` JS interop path, not by POSTing to the server-side `/logout` endpoint, so no client code changes are needed.
  - **Server-side Blazor using `AuthenticationStateProvider` / `SignOutAsync` is unaffected.** The new gate only applies to direct HTTP POSTs to `/logout`. Components that call `AuthenticationStateProvider.GetAuthenticationStateAsync()` or sign out through the scheme handler continue to work unchanged.
  - **Graceful degradation when antiforgery is not configured.** The check is performed inside the endpoint handler by explicitly resolving `IAntiforgery` from request services (not via endpoint metadata / middleware coupling). This means the `/logout` endpoint works correctly on every pipeline shape: (a) minimal API with both `AddAntiforgery()` and `UseAntiforgery()` wired — token is validated by middleware and re-checked by the handler (idempotent); (b) MVC / Razor Pages hosts that call `AddControllersWithViews()` or `AddRazorPages()` (which transitively register `IAntiforgery`) but do not call `UseAntiforgery()` — the handler validates the token directly; (c) hosts that reuse `MapLoginAndLogout` without any antiforgery configuration — the handler skips validation and `RequireAuthorization()` + cookie `SameSite=Lax` remain the CSRF gate, matching pre-4.8.0 behavior. For scenario (c), a single warning is logged at endpoint map time recommending that `AddAntiforgery()` be configured.

- **`/MicrosoftIdentity/Account/Challenge` — `%2f` / `%5c` defense-in-depth.** In addition to the path-and-query re-check for protocol-relative shapes (`//host`, `/\host`), `redirectUri` values whose path begins with `/%2f`, `/%5c`, `/%2F`, or `/%5C` are now rejected and coerced to `~/`. Browsers per RFC 3986 treat these as literal path characters (a direct hit yields a 404), so this change does not affect legitimate deep-links. It guards against misconfigured reverse proxies (NGINX, IIS ARR, F5) that can decode `%2f` → `/` while rewriting `Location` headers, which would otherwise reopen the protocol-relative bypass after the proxy pass.

### Dependencies updates
- Upgrade Microsoft Application Insights packages. See [#3763](https://github.com/AzureAD/microsoft-identity-web/pull/3763).
- Bump net8/net9/net10 runtime package baselines to patched crypto servicing versions. See [#3779](https://github.com/AzureAD/microsoft-identity-web/pull/3779).

### Documentation
- Clarify managed identity credential types for containerized vs. VM/App Service deployments. See [#3585](https://github.com/AzureAD/microsoft-identity-web/pull/3585).
- Add examples for using PostgreSQL as a distributed token cache. See [#3766](https://github.com/AzureAD/microsoft-identity-web/pull/3766).

## 4.7.0

### Bug fixes
- Updates to Microsoft.Identity.Abstractions 12.0.0 to revert breaking changes introduced in Abstractions 11.0.0. (On .NET 10 target, `Certificate` extension method in `CredentialDescription` was reverted to normal property.) See [#3767](https://github.com/AzureAD/microsoft-identity-web/pull/3767).

## 4.6.0

### New features
- Aspire / Blazor helpers and documentation [#3723](https://github.com/AzureAD/microsoft-identity-web/pull/3723)
- AI Skills and Aspire DevApp demonstrating Blazor authentication components [#3721](https://github.com/AzureAD/microsoft-identity-web/pull/3721)

### Dependencies updates
- Bump MSAL to 4.83.1
- Bump Abstractions to 11.2

## 4.6.0

### New features
Aspire / Blazor helpers and documentation [#3723](https://github.com/AzureAD/microsoft-identity-web/pull/3723)
AI Skills and Aspire DevApp demonstrating Blazor authentication components [#3721](https://github.com/AzureAD/microsoft-identity-web/pull/3721)

### Dependencies updates
Bump MSAL to 4.83.1
Bump Abstractions to 11.2

## 4.5.0

### New features
- Add support for certificate store lookup by subject name. See [#3742](https://github.com/AzureAD/microsoft-identity-web/pull/3742).

### Dependencies updates
- Bump minimatch in /tests/DevApps/SidecarAdapter/typescript. See [#3739](https://github.com/AzureAD/microsoft-identity-web/pull/3739).
- Bump rollup from 4.52.3 to 4.59.0 in /tests/DevApps/SidecarAdapter/typescript. See [#3740](https://github.com/AzureAD/microsoft-identity-web/pull/3740).

## 4.4.0

### New features
- Add AOT-compatible web API authentication for .NET 10+. See [#3705](https://github.com/AzureAD/microsoft-identity-web/pull/3705) and [#3664](https://github.com/AzureAD/microsoft-identity-web/pull/3664).
- Propagate long-running web API session key back to callers in user token acquisition. See [#3728](https://github.com/AzureAD/microsoft-identity-web/pull/3728).
- Add OBO event initialization for OBO APIs. See [#3724](https://github.com/AzureAD/microsoft-identity-web/pull/3724).
- Add support for calling `WithClientClaims` flow for token acquisition. See [#3623](https://github.com/AzureAD/microsoft-identity-web/pull/3623).
- Add `OnBeforeTokenAcquisitionForOnBehalfOf` event. See [#3680](https://github.com/AzureAD/microsoft-identity-web/pull/3680).

### Bug fixes
- Throw `InvalidOperationException` with actionable message when a custom credential is not registered. See [#3626](https://github.com/AzureAD/microsoft-identity-web/pull/3626).
- Fix event firing for `InvokeOnBeforeTokenAcquisitionForOnBehalfOfAsync`. See [#3717](https://github.com/AzureAD/microsoft-identity-web/pull/3717).
- Update `OnBeforeTokenAcquisitionForOnBehalfOf` to construct `ClaimsPrincipal` from token. See [#3714](https://github.com/AzureAD/microsoft-identity-web/pull/3714).
- Add a retry counter for acquire token and updated tests with a fake secret. See [#3682](https://github.com/AzureAD/microsoft-identity-web/pull/3682).
- Fix OBO user error handling. See [#3712](https://github.com/AzureAD/microsoft-identity-web/pull/3712).
- Fix override merging for app token (and others). See [#3644](https://github.com/AzureAD/microsoft-identity-web/pull/3644).
- Fix certificate reload logic to only trigger on certificate-specific errors. See [#3653](https://github.com/AzureAD/microsoft-identity-web/pull/3653).
- Update ROPC flow CCA to pass `SendX5C` to MSAL. See [#3671](https://github.com/AzureAD/microsoft-identity-web/pull/3671).

### Dependencies updates
- Bump `qs` in `/tests/DevApps/SidecarAdapter/typescript`. See [#3725](https://github.com/AzureAD/microsoft-identity-web/pull/3725).
- Downgrade Microsoft.Extensions.Configuration.Binder to 2.1.0 on .NET Framework. See [#3730](https://github.com/AzureAD/microsoft-identity-web/pull/3730).
- Update .NET SDK to 10.0.103 to address DOTNET-Security-10.0 vulnerability. See [#3726](https://github.com/AzureAD/microsoft-identity-web/pull/3726).
- Upgrade to Microsoft.Identity.Abstractions 11 for AoT compatibility. See [#3699](https://github.com/AzureAD/microsoft-identity-web/pull/3699).
- Update to MSAL 4.81.0. See [#3665](https://github.com/AzureAD/microsoft-identity-web/pull/3665).

### Documentation
- Add documentation for auto-generated session key for long-running OBO session. See [#3729](https://github.com/AzureAD/microsoft-identity-web/pull/3729).
- Improve the Aspire doc article and skills. See [#3695](https://github.com/AzureAD/microsoft-identity-web/pull/3695).
- Add an article and agent skill to add Entra ID to an Aspire app. See [#3689](https://github.com/AzureAD/microsoft-identity-web/pull/3689).
- Fix misleading comment in `CertificatelessOptions.ManagedIdentityClientId`. See [#3667](https://github.com/AzureAD/microsoft-identity-web/pull/3667).
- Add Copilot explore tool functionality. See [#3694](https://github.com/AzureAD/microsoft-identity-web/pull/3694).

### Fundamentals
- Remove unnecessary warning suppression. See [#3715](https://github.com/AzureAD/microsoft-identity-web/pull/3715).
- Migrate labs to Lab.API 2.x (first pass). See [#3710](https://github.com/AzureAD/microsoft-identity-web/pull/3710).
- Update Sidecar E2E test constants. See [#3693](https://github.com/AzureAD/microsoft-identity-web/pull/3693).
- Fix intermittent failures in `CertificatesObserverTests`. See [#3687](https://github.com/AzureAD/microsoft-identity-web/pull/3687).
- Add validation baseline exclusions. See [#3684](https://github.com/AzureAD/microsoft-identity-web/pull/3684).
- Add dSTS integration tests. See [#3677](https://github.com/AzureAD/microsoft-identity-web/pull/3677).
- Fix FIC test. See [#3663](https://github.com/AzureAD/microsoft-identity-web/pull/3663).
- Update IdentityWeb version, build logic, and validation. See [#3659](https://github.com/AzureAD/microsoft-identity-web/pull/3659).

## 4.4.0-preview.1

### New features
- Add AOT-compatible web API authentication for .NET 10+. See [#3705](https://github.com/AzureAD/microsoft-identity-web/pull/3705) and [#3664](https://github.com/AzureAD/microsoft-identity-web/pull/3664).
- Propagate long-running web API session key back to callers in user token acquisition. See [#3728](https://github.com/AzureAD/microsoft-identity-web/pull/3728).
- Add OBO event initialization for OBO APIs. See [#3724](https://github.com/AzureAD/microsoft-identity-web/pull/3724).
- Add support for calling `WithClientClaims` flow for token acquisition. See [#3623](https://github.com/AzureAD/microsoft-identity-web/pull/3623).
- Add `OnBeforeTokenAcquisitionForOnBehalfOf` event. See [#3680](https://github.com/AzureAD/microsoft-identity-web/pull/3680).

### Bug fixes
- Throw `InvalidOperationException` with actionable message when a custom credential is not registered. See [#3626](https://github.com/AzureAD/microsoft-identity-web/pull/3626).
- Fix event firing for `InvokeOnBeforeTokenAcquisitionForOnBehalfOfAsync`. See [#3717](https://github.com/AzureAD/microsoft-identity-web/pull/3717).
- Update `OnBeforeTokenAcquisitionForOnBehalfOf` to construct `ClaimsPrincipal` from token. See [#3714](https://github.com/AzureAD/microsoft-identity-web/pull/3714).
- Add a retry counter for acquire token and updated tests with a fake secret. See [#3682](https://github.com/AzureAD/microsoft-identity-web/pull/3682).
- Fix OBO user error handling. See [#3712](https://github.com/AzureAD/microsoft-identity-web/pull/3712).
- Fix override merging for app token (and others). See [#3644](https://github.com/AzureAD/microsoft-identity-web/pull/3644).
- Fix certificate reload logic to only trigger on certificate-specific errors. See [#3653](https://github.com/AzureAD/microsoft-identity-web/pull/3653).
- Update ROPC flow CCA to pass `SendX5C` to MSAL. See [#3671](https://github.com/AzureAD/microsoft-identity-web/pull/3671).

### Dependencies updates
- Bump `qs` in `/tests/DevApps/SidecarAdapter/typescript`. See [#3725](https://github.com/AzureAD/microsoft-identity-web/pull/3725).
- Downgrade Microsoft.Extensions.Configuration.Binder to 2.1.0 on .NET Framework. See [#3730](https://github.com/AzureAD/microsoft-identity-web/pull/3730).
- Update .NET SDK to 10.0.103 to address DOTNET-Security-10.0 vulnerability. See [#3726](https://github.com/AzureAD/microsoft-identity-web/pull/3726).
- Upgrade to Microsoft.Identity.Abstractions 11 for AoT compatibility. See [#3699](https://github.com/AzureAD/microsoft-identity-web/pull/3699).
- Update to MSAL 4.81.0. See [#3665](https://github.com/AzureAD/microsoft-identity-web/pull/3665).

### Documentation
- Add documentation for auto-generated session key for long-running OBO session. See [#3729](https://github.com/AzureAD/microsoft-identity-web/pull/3729).
- Improve the Aspire doc article and skills. See [#3695](https://github.com/AzureAD/microsoft-identity-web/pull/3695).
- Add an article and agent skill to add Entra ID to an Aspire app. See [#3689](https://github.com/AzureAD/microsoft-identity-web/pull/3689).
- Fix misleading comment in `CertificatelessOptions.ManagedIdentityClientId`. See [#3667](https://github.com/AzureAD/microsoft-identity-web/pull/3667).
- Add Copilot explore tool functionality. See [#3694](https://github.com/AzureAD/microsoft-identity-web/pull/3694).

### Fundamentals
- Remove unnecessary warning suppression. See [#3715](https://github.com/AzureAD/microsoft-identity-web/pull/3715).
- Migrate labs to Lab.API 2.x (first pass). See [#3710](https://github.com/AzureAD/microsoft-identity-web/pull/3710).
- Update Sidecar E2E test constants. See [#3693](https://github.com/AzureAD/microsoft-identity-web/pull/3693).
- Fix intermittent failures in `CertificatesObserverTests`. See [#3687](https://github.com/AzureAD/microsoft-identity-web/pull/3687).
- Add validation baseline exclusions. See [#3684](https://github.com/AzureAD/microsoft-identity-web/pull/3684).
- Add dSTS integration tests. See [#3677](https://github.com/AzureAD/microsoft-identity-web/pull/3677).
- Fix FIC test. See [#3663](https://github.com/AzureAD/microsoft-identity-web/pull/3663).
- Update IdentityWeb version, build logic, and validation. See [#3659](https://github.com/AzureAD/microsoft-identity-web/pull/3659).

## 4.3.0

### New features
- Added token binding (mTLS PoP) scenario for confidential client (app-only) token acquisition and downstream API calls. See [#3622](https://github.com/AzureAD/microsoft-identity-web/pull/3622).

### Dependencies updates
- Bumped **qs** from 6.14.0 to 6.14.1 in /tests/DevApps/SidecarAdapter/typescript. See [#3660]( https://github.com/AzureAD/microsoft-identity-web/pull/3660).

### Documentation
- Modernized Identity Web documentation, which is now can be found in [docs](https://github.com/AzureAD/microsoft-identity-web/tree/master/docs). See [#3566](https://github.com/AzureAD/microsoft-identity-web/pull/3566).
- Added token binding (mTLS PoP) documentation. See [#3661](https://github.com/AzureAD/microsoft-identity-web/pull/3661).

## 4.2.0

### New features
- Added CAE claims support for FIC + Managed Identity. See [#3647](https://github.com/AzureAD/microsoft-identity-web/pull/3647) for details.
- Added `AddMicrosoftIdentityMessageHandler` extension methods for `IHttpClientBuilder`. See [#3649](https://github.com/AzureAD/microsoft-identity-web/pull/3649) for details.

### Bug fixes
- Fixed tenant not being propagated in credential FIC acquisition. See [#3633](https://github.com/AzureAD/microsoft-identity-web/pull/3633) for details.
- Fixed `ForAgentIdentity` hardcoded 'AzureAd' `ConfigurationSection` to respect `AuthenticationOptionsName`. See [#3635](https://github.com/AzureAD/microsoft-identity-web/pull/3635) for details.
- Fixed `GetTokenAcquirer` to propagate `MicrosoftEntraApplicationOptions` properties. See [#3651](https://github.com/AzureAD/microsoft-identity-web/pull/3651) for details.
- Added meaningful error message when identity configuration is missing. See [#3637](https://github.com/AzureAD/microsoft-identity-web/pull/3637) for details.

### Dependencies updates
- Update Microsoft.Identity.Abstractions to version 10.0.0.
- Bump express from 5.1.0 to 5.2.0 in /tests/DevApps/SidecarAdapter/typescript. [#3636](https://github.com/AzureAD/microsoft-identity-web/pull/3636)
- Bump jws from 3.2.2 to 3.2.3 in /tests/DevApps/SidecarAdapter/typescript. [#3641](https://github.com/AzureAD/microsoft-identity-web/pull/3641)

### Fundamentals
- Update support policy. [#3656](https://github.com/AzureAD/microsoft-identity-web/pull/3656)
- Update agent identity coordinates in E2E tests after deauth. [#3640](https://github.com/AzureAD/microsoft-identity-web/pull/3640)
- Update E2E agent identity configuration to new tenant. [#3646](https://github.com/AzureAD/microsoft-identity-web/pull/3646)

## 4.1.1

### Bug fixes
- Authority-only configuration parsing improvements: Early parsing of Authority into Instance/TenantId and defensive fallback in PrepareAuthorityInstanceForMsal. Behavior is backward compatible; Authority is still ignored when Instance/TenantId explicitly provided—now surfaced via a warning. See [#3612](https://github.com/AzureAD/microsoft-identity-web/issues/3612).

### New features
- Added warning diagnostics for conflicting Authority vs Instance/TenantId: Emitting a single structured warning when both styles are provided. See [#3611](https://github.com/AzureAD/microsoft-identity-web/issues/3611).

### Fundamentals
- Expanded authority test matrix: Coverage for AAD (v1/v2), B2C (/tfp/ normalization, policy path), CIAM (PreserveAuthority), query parameters, scheme-less forms, and conflict scenarios. See [#3610](https://github.com/AzureAD/microsoft-identity-web/issues/3610).

4.1.0
=========
### New features
- Migrate to .NET 10 GA. [#3449](https://github.com/AzureAD/microsoft-identity-web/pull/3449) and [#3590](https://github.com/AzureAD/microsoft-identity-web/pull/3590)

### Dependencies updates
- Bump MSAL.NET to version [4.79.2](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/releases/tag/4.79.2) and handle changes to deprecated WithExtraQueryParameters APIs. [#3583](https://github.com/AzureAD/microsoft-identity-web/pull/3583)
- Update Microsoft.IdentityModel and Abstractions versions. [#3604](https://github.com/AzureAD/microsoft-identity-web/pull/3604)
- Update coverlet.collector to 6.0.4. [#3587](https://github.com/AzureAD/microsoft-identity-web/pull/3587)
- Update package validation baseline version to 4.0.0. [#3589](https://github.com/AzureAD/microsoft-identity-web/pull/3589)
- Bump js-yaml from 4.1.0 to 4.1.1 in /tests/DevApps/SidecarAdapter/typescript. [#3595](https://github.com/AzureAD/microsoft-identity-web/pull/3595)

### Entra ID SDK sidecar
- Restrict hosts to localhost for sidecar. [#3579](https://github.com/AzureAD/microsoft-identity-web/pull/3579)
- Update http file to match endpoints. [#3555](https://github.com/AzureAD/microsoft-identity-web/pull/3555)
- Revise sidecar issue template for Entra ID. [#3577](https://github.com/AzureAD/microsoft-identity-web/pull/3577)

### Documentation
- Update README to include Entra SDK container info. [#3578](https://github.com/AzureAD/microsoft-identity-web/pull/3578)

### Fundamentals
- Include NET 9.0 in template-install-dependencies. [#3593](https://github.com/AzureAD/microsoft-identity-web/pull/3593)
- Fix CodeQL alerts. [#3591](https://github.com/AzureAD/microsoft-identity-web/pull/3591)
- Suppression file is needed. [#3592](https://github.com/AzureAD/microsoft-identity-web/pull/3592)

4.0.1
=========
## Bugs fixes
* Correctly compute Application Key when credential usage fails. [#3487](https://github.com/AzureAD/microsoft-identity-web/pull/3562)
* Fix bugs where agent user identities didn't work with non-default authentication schemes. [#3487](https://github.com/AzureAD/microsoft-identity-web/pull/3568)

## Fundamentals
* Update .net version to CG compliance [#3487](https://github.com/AzureAD/microsoft-identity-web/pull/3561)

## Entra ID SDK sidecar
* Configure Sidecar to default AllowWebApiToBeAuthorizedByACL to true as the container doesn't do authZ [#3487](https://github.com/AzureAD/microsoft-identity-web/pull/3557)

4.0.0
=========
### Breaking Changes
**Removed support for .NET 6.0 and .NET 7.0** - Microsoft Identity Web 4.0.0 no longer targets .NET 6.0 and .NET 7.0, following Microsoft's support lifecycle. The supported target frameworks are now .NET 8.0, .NET 9.0, .NET Framework 4.6.2, .NET Framework 4.7.2, and .NET Standard 2.0.

### New features
- Various improvements to performance logging, authentication, and credential loading capabilities.
- Bumped MSAL.NET to 4.77.1
- Added credential description extensibility. For details, see [#3487](https://github.com/AzureAD/microsoft-identity-web/pull/3487)
- Added a new CerticateObserverAction type: SuccessfullyUsed and support for multiple certificate observers for improved certificate lifecycle management and telemetry. See [#3505](https://github.com/AzureAD/microsoft-identity-web/pull/3505)
- Add specification of OID (in addition to upn) when requesting an authorization header for Agent User Identity. See [#3513](https://github.com/AzureAD/microsoft-identity-web/pull/3513)
- Added ClaimsPrincipal and ClaimsIdentity extension methods for agent identity detection in web APIs enabling developers to easily detect agent identities and retrieve parent agent blueprint from token claims. See [#3515](https://github.com/AzureAD/microsoft-identity-web/pull/3515)
- Added MicrosoftIdentityMessageHandler for flexible HttpClient authentication. Provides composable alternative to DownstreamApi with per-request authentication configuration. Supports WWW-Authenticate challenge handling. See [#3503](https://github.com/AzureAD/microsoft-identity-web/pull/3503)
- Support for multiple certificate observers. See [#3506](https://github.com/AzureAD/microsoft-identity-web/pull/3506)
- The Microsoft.Identity.Web.Sidecar will provide a container solution for validation and token acquisition in any-language. See [#3524](https://github.com/AzureAD/microsoft-identity-web/pull/3524)

### Bug Fixes
- Fixed TokenAcquirerFactory null reference when AppContext.BaseDirectory is root path. See [#3443](https://github.com/AzureAD/microsoft-identity-web/pull/3443)
- Fixed IDW10405 error when using managed identity with common tenant. See [#3415](https://github.com/AzureAD/microsoft-identity-web/pull/3415)
- Removed hard dependency on IConfiguration in OidcIdpSignedAssertionLoader. See [#3414](https://github.com/AzureAD/microsoft-identity-web/pull/3414)

### Fundamentals
- Various improvements to .NET support and dependency optimizations.
- Added doc for Agent identities. See [Agent identities](src/Microsoft.Identity.Web.AgentIdentities/README.AgentIdentities.md)
- Combined and fixed test collections. See [#3472](https://github.com/AzureAD/microsoft-identity-web/pull/3472)
- Migrate repository agent rules from .clinerules to agents.md. See [#3475](https://github.com/AzureAD/microsoft-identity-web/pull/3475)
- Add .NET 6.x setup step to dotnetcore.yml workflow, as the default build agents don't have it any longer. See [#3489](https://github.com/AzureAD/microsoft-identity-web/pull/3489)
- Renamed NET 7 tests to ThreadingTests for framework independence. See [#3501](https://github.com/AzureAD/microsoft-identity-web/pull/3501)

3.14.1
=======
##  Bug fix
- Support client secrets with agent user identities. See [#3470](https://github.com/AzureAD/microsoft-identity-web/issues/3470) for details.

3.14.0
=======
## New features
- Support multi-tenant agent user identities. See [#3461](https://github.com/AzureAD/microsoft-identity-web/issues/3461) for details.
- Id Web now allows for passing of ExtraBodyParameters. See [#3463](https://github.com/AzureAD/microsoft-identity-web/issues/3463) for details.

3.13.2
=======
### Dependencies updates
- Updated MSAL.NET to version [4.76.0](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/releases/tag/4.76.0)

3.13.1
=======
### Dependencies updates
- Microsoft.IdentityModel updated to version [8.14.0](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.14.0).

3.13.0
=======
### Dependencies updates
- Microsoft.IdentityModel updated to version [8.13.1](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.13.1).
- Microsoft.Abstractions updated to version [9.3.0](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/9.3.) and using IAuthenticationSchemeInformationProvider from that library, deprecating the interface of the same name in Microsoft.Identity.Web (introduced in 3.12.0).

### Bug fixes
- Fixed an issue with instantiation of TokenAcquirerFactory when AppContext.BaseDirectory is root path. See PR [#3443](https://github.com/AzureAD/microsoft-identity-web/pull/3443) for details.

### Fundamentals
- Use cloud user in tests. See PR [#3441](https://github.com/AzureAD/microsoft-identity-web/pull/3441) and [#3442](https://github.com/AzureAD/microsoft-identity-web/pull/3442) for details.

3.12.0
=======
### Dependencies updates
- Updated MSAL to version 4.74.1 part of [#3398](https://github.com/AzureAD/microsoft-identity-web/pull/3435).

## Bug fix
Reload certificates for all client credential based issues to solve the issue that when a bad certificate was installed on the machine and picked up, and subsequently rotated, a service restart was needed for the new certificate to be used. See issue [#3429](https://github.com/AzureAD/microsoft-identity-web/issues/3429) and PR [#3430](https://github.com/AzureAD/microsoft-identity-web/pull/3430)

## New features
* Include the thrown exception in CertificateChangeEventArg. See PR [#3428](https://github.com/AzureAD/microsoft-identity-web/pull/3428) for better supportabiliby.
* Support for Agent User identities. See PR [#3435](https://github.com/AzureAD/microsoft-identity-web/pull/3435)

3.11.0
=======
### Dependencies updates
- Updated `global.json` to the latest .NET 9 runtime framework 9.0.108. See PR [#3422](https://github.com/AzureAD/microsoft-identity-web/pull/3422) for details.

### Bug fixes
- Fix `IDW10405` error when using managed identity with common tenant. See PR [#3415](https://github.com/AzureAD/microsoft-identity-web/pull/3415) for details.
- Fix `OidcIdpSignedAssertionLoader` to remove hard dependency on IConfiguration registration. See PR [#3414](https://github.com/AzureAD/microsoft-identity-web/pull/3414) for details.

### New feature
- Add support for `ExtraHeaderParameters` and `ExtraQueryParameters` properties on `DownstreamApiOptions` to simplify adding custom headers and query parameters to downstream API requests. See PR [#3413](https://github.com/AzureAD/microsoft-identity-web/pull/3413) for details.
- Add better support for Azure SDK. For details see [Readme-Azure](./src/Microsoft.Identity.Web.Azure/README-Azure.md) and PR [#3416](https://github.com/AzureAD/microsoft-identity-web/pull/3416)

3.10.0
=======
### Dependencies updates
- Updated MSAL to version 4.73.1 [#3398](https://github.com/AzureAD/microsoft-identity-web/pull/3398).
- Updated `global.json` to the latest .NET 9 runtime framework 9.0.107 [#3385](https://github.com/AzureAD/microsoft-identity-web/pull/3385).

### New feature
- Added support for Agent Identities [#3396](https://github.com/AzureAD/microsoft-identity-web/issues/3396), [#3402](https://github.com/AzureAD/microsoft-identity-web/pull/3402).
  introducing the `Microsoft.Identity.Web.AgentIdentities` package .

### Bug fixes
- Processed codeQL issues

### Fundamentals
- improved unit tests for OidcFic with the new SignedAssertionFmiPath

3.9.4
=======
### Package updates
- Microsoft.IdentityModel updated to version [8.12.1](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.12.1).

### Bug fix
- Updates the `DefaultAuthorizationHeaderProvider` to update the `AcquireTokenOptions.LongRunningWebApiSessionKey` after the token is acquired so that the key can be used in the next OBO call. See PR [#3381](https://github.com/AzureAD/microsoft-identity-web/pull/3381) for details.

### Fundamentals
- Update .NET SDK version to 9.0.107 used when building or running the code. See [#3385](https://github.com/AzureAD/microsoft-identity-web/pull/3385) for details.
- Improved test coverage for managed identity flows. See [#3350](https://github.com/AzureAD/microsoft-identity-web/pull/3350) for details.

3.9.3
=======
### Package updates
- Microsoft.IdentityModel updated to version [8.12.0](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.12.0).

### Fundamentals
- Add `.clinerules` to help with AI tooling.
- **Update PublicApiAnalyzers and BannedApiAnalyzers to 4.14.0**
  Upgraded analyzer packages for improved diagnostics and code consistency (in particular delegates are added).
  For details see [#3379](https://github.com/AzureAD/microsoft-identity-web/pull/3379)

3.9.2
=======
### Package updates
- Microsoft.IdentityModel updated to version [8.11.0](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.11.0).
- MSAL.NET updated to version [MSAL.NET 4.72.1](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/tag/4.72.1).

### Fundamentals:
- Fix invalid comparisons in prop and csproj files. For details see [#3297](https://github.com/AzureAD/microsoft-identity-web/pull/3297).

3.9.1
========
### Package updates
- Microsoft.Identity.Abstractions updated to version [9.1.0](https://github.com/AzureAD/azure-identity-abstractions/releases/tag/9.1.0).

### Fundamentals
- Fix AoT warnings. For details see [#3366](https://github.com/AzureAD/microsoft-identity-web/pull/3366).

3.9.0
========
### Package updates
- Microsoft.IdentityModel updated to version [8.10.0](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.10.0).
- MSAL.NET updated to version [MSAL.NET 4.72.0](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/tag/4.72.0).

### Bug fixes
- Fixed issue where RequiredScopeOrAppPermission extension method didn’t work with Minimal APIs. See [#3323](https://github.com/AzureAD/microsoft-identity-web/issues/3323).
- Resolved IL warnings from AddDownstreamApis in NativeAOT projects. See [#3355](https://github.com/AzureAD/microsoft-identity-web/issues/3360).
- Ensured AcquireTokenForConfidentialClient correctly passes MSAL exceptions. See [#3345](https://github.com/AzureAD/microsoft-identity-web/issues/3345).
- Prevented null reference when accessing MergedOptions instance. See [#3337](https://github.com/AzureAD/microsoft-identity-web/issues/3337).

### New feature
 - Added optional login_hint and domain_hint support to AccountController.SignIn endpoint. See [#3244](https://github.com/AzureAD/microsoft-identity-web/issues/3244) and [#3348](https://github.com/AzureAD/microsoft-identity-web/pull/3348/files).

### Fundamentals
- Introduced Long-Term Support (LTS) policy. See [#3357](https://github.com/AzureAD/microsoft-identity-web/commit/b6ff65bb4f49289c914100c3a382fa16da2b5508).
- Added tests to validate xms_cc (client capability) forwarding in CCA flows. See [#3349](https://github.com/AzureAD/microsoft-identity-web/issues/3349).

### External contributions
Thank you @evan-buss for your contribution and fixing the issue where RequiredScopeOrAppPermission extension method didn’t work with Minimal APIs. See [#3323](https://github.com/AzureAD/microsoft-identity-web/issues/3323).
Thank you @neha-bhargava for your contribution and ensuring AcquireTokenForConfidentialClient correctly passes MSAL exceptions. See [#3345](https://github.com/AzureAD/microsoft-identity-web/issues/3345).

3.8.4
========
### Package updates
- Microsoft.IdentityModel updated to version [8.9.0](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.9.0).
- MSAL.NET updated to version [MSAL.NET 4.71.0](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/tag/4.71.0).

### Bug fixes
- Fixed the issue where FmiPath was not persisted when copying/reinitializing AcquireTokenOptions. See [#3336](https://github.com/AzureAD/microsoft-identity-web/issues/3336).

### New feature
- Added support for Linux-friendly devcontainers. See [#3333](https://github.com/AzureAD/microsoft-identity-web/issues/3333) and [#3339](https://github.com/AzureAD/microsoft-identity-web/pull/3339).

### Fundamentals
- Removed System.Text.Json as an explicit dependency for .NET Core targets. See [#3331](https://github.com/AzureAD/microsoft-identity-web/issues/3331).

3.8.3
========
### Package updates
- Updated to Microsoft.IdentityModel.* [8.8.0](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.8.0)
- Updated to [MSAL.NET 4.70.1](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/tag/4.70.1)

### New feature
- `TokenAcquistion.cs` adds its service provider to the acquisition options. See issue [#3315](https://github.com/AzureAD/microsoft-identity-web/issues/3315) for details.

3.8.2
========
- Updated to Microsoft.Identity.Abstractions [9.0.0](https://github.com/AzureAD/microsoft-identity-abstractions-for-dotnet/releases/tag/9.0.0)

### New feature
- An exception is now thrown if MSAL `TokenCacheNotificationArgs` indicates that distributed cache is configured when it should not have been. See [#3304](https://github.com/AzureAD/microsoft-identity-web/issues/3304).
- Added support for federated identity credentials with AT_POP. See [#3299](https://github.com/AzureAD/microsoft-identity-web/pull/3299).

3.8.1
========
### New features
- Updated to Microsoft.IdentityModel.* [8.7.0](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.7.0)

### Bug fixes
- Pins Microsoft.Extensions.Http dependency version to 3.1.3 for .NET Framework and .NET Standard and uses inbox version for .NET Core. See [#3145](https://github.com/AzureAD/microsoft-identity-web/issues/3145).

3.8.0
========
### New feature
- Updated to Microsoft.IdentityModel.* [8.6.1](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.6.1)
- Updated to [MSAL.NET](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet) 4.69.1
- Updated the Json Schema to include extensibility for signed assertion providers. See [#3235](https://github.com/AzureAD/microsoft-identity-web/pull/3235)
- Added support for Federation Identity Credential on any OIDC Idp (FIC+OIDC credential provider). See [#3255](https://github.com/AzureAD/microsoft-identity-web/pull/3255)
- Support for acquiring token for Federation Managed Identity (FMI). Supports the `FmiPath` property of `AcquireTokenOptions`. See [#3247](https://github.com/AzureAD/microsoft-identity-web/issues/3247)
- Downstream APIs now support Authorization headers with a custom SAML bearer syntax. See [#3273](https://github.com/AzureAD/microsoft-identity-web/pull/3273)

## Bug fixes
- TokenAcquirerFactory is now thread safe. See [#3274](https://github.com/AzureAD/microsoft-identity-web/pull/3274)
- Fix a bug in the parsing of the token in the authority. See [#3261](https://github.com/AzureAD/microsoft-identity-web/pull/3261)

## Fundamentals
- Removed old Blazorwasm sample, wasm-tools and added new blazor web API: [#3259](https://github.com/AzureAD/microsoft-identity-web/pull/3259), [#3257](https://github.com/AzureAD/microsoft-identity-web/pull/3257), [#3254](https://github.com/AzureAD/microsoft-identity-web/pull/3254)
- Modified the build so that, in CI/CD internal builds, the NuGet.org NuGet source is replaced by a managed Nuget source. More verbose information added. See [#3263](https://github.com/AzureAD/microsoft-identity-web/pull/3263)
- Fixed CS8602 Warnings in Weather.razor (BlazorApp) – Handle Nullable forecasts and user.Identity. See [#3266](https://github.com/AzureAD/microsoft-identity-web/pull/3266),

## New Contributors
* @sthanu98 made their first contribution in [#3273](https://github.com/AzureAD/microsoft-identity-web/pull/3273). Thank you!

3.7.1
========
- Updated to Microsoft.IdentityModel.* [8.5.0](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.5.0)

3.7.0
========
- Updated to Microsoft.Identity.Abstractions [8.1.0](https://github.com/AzureAD/microsoft-identity-abstractions-for-dotnet/releases/tag/8.1.0)
- Updated to Microsoft.IdentityModel.* [8.4.0](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/8.4.0)

### New Feature
- IdentityWeb now provides extensibility to `DefaultCredentialsLoader` so that partner teams, or an SDK on top of IdWeb, can bring their own credential providers. See [#3220](https://github.com/AzureAD/microsoft-identity-web/issues/3220) for details.

## Bug fixes
- The merged options are now being passed to MSAL for the CCA ROPC scenario. See [#3207](https://github.com/AzureAD/microsoft-identity-web/issues/3207) for details.

3.6.2
========
- Updated to Microsoft.Identity.Abstractions [8.0.0](https://github.com/AzureAD/microsoft-identity-abstractions-for-dotnet/releases/tag/8.0.0)

## Fundamentals
- Clean-up the tests that were using properties removed in Abstractions 8.0.0. See issue [#3212](https://github.com/AzureAD/microsoft-identity-web/issues/3212) for details.

3.6.1
========
- Updated to Microsoft.Identity.Abstractions [7.2.1](https://github.com/AzureAD/microsoft-identity-abstractions-for-dotnet/releases/tag/7.2.1)

3.6.0
========
- Updated to Microsoft.IdentityModel.* 8.3.1
- Updated to [MSAL.NET](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet) 4.67.2

## Bug fixes
- Checks that B2C tokens don't contain the claims used by Identity Web to represent the home tenant and object ID (obtained from the UserInfo endpoint). See https://github.com/AzureAD/microsoft-identity-web/pull/3131
- Remove explicit locking in `OpenIdConnectCachingSecurityTokenProvider`. See Issue [#3078](https://github.com/AzureAD/microsoft-identity-web/issues/3078)


## Fundamentals
- Fix Null Reference Exception in OwinTokenAcquirerFactory + other OWIN cleanup. See https://github.com/AzureAD/microsoft-identity-web/pull/3183
- Re-add code coverage comments & scope to src files. See https://github.com/AzureAD/microsoft-identity-web/issues/3177

3.5.0
========
- Updated to Microsoft.IdentityModel.* 8.3.0

## Bug fixes
* Ensure Singleton registration for TokenAcquisition Services when TokenAcquirerFactory is null. See https://github.com/AzureAD/microsoft-identity-web/pull/3155
* Dont modify the merged options when building the confidential client. See https://github.com/AzureAD/microsoft-identity-web/pull/3137

## Fundamentals
* Install all .NET versions in pipeline, including .NET 9. See https://github.com/AzureAD/microsoft-identity-web/pull/3152
* Upgrade to C# 13. See https://github.com/AzureAD/microsoft-identity-web/pull/3138
* Specify sdk version in global.json. See https://github.com/AzureAD/microsoft-identity-web/pull/3156
* Disable Coverage PR comments. See in https://github.com/AzureAD/microsoft-identity-web/pull/3159

3.4.0
========
- Updated to Microsoft.IdentityModel.* 8.2.1
- Updated to Microsoft.Identity.Abstractions 7.2.0

### New features
- Add ROPC flow support for confidential client applications. See [3091](https://github.com/AzureAD/microsoft-identity-web/issues/3091), [3129](https://github.com/AzureAD/microsoft-identity-web/issues/3129), [3139](https://github.com/AzureAD/microsoft-identity-web/issues/3139).
- Allow multi-tenant applications to specify the AppHomeTenantId to be used for client credentials. See [3121](https://github.com/AzureAD/microsoft-identity-web/issues/3121), [3132](https://github.com/AzureAD/microsoft-identity-web/pull/3132).
- Update to use .NET 9 GA. See [3127](https://github.com/AzureAD/microsoft-identity-web/issues/3127).

3.3.1
========
- Updated to Microsoft.IdentityModel.* 8.2.0

### Supportability
- Added JSON schema support for Microsoft.Identity.Web configuration. This allows for schema validation in the `appsettings.json`, improving configuration accuracy and developer experience. To use it, add the following at the top of your appsettings.json:
`"$schema": "https://github.com/AzureAD/microsoft-identity-web/blob/master/JsonSchemas/microsoft-identity-web.json"`
This update enhances the configuration process by providing clear structure and validation for settings used in Microsoft.Identity.Web. See PR [#3119](https://github.com/AzureAD/microsoft-identity-web/pull/3119) for details.

### Fundamentals
- Fix a flaky test in the L1L2Cache tests. See PR [#3122](https://github.com/AzureAD/microsoft-identity-web/pull/3122) for details.

3.3.0
========
- Updated to Microsoft.Identity.Client 4.66.0
- Update system.Text.Json to 8.0.5 CVE-2024-43485
- Updated to .NET 9 RC2

### New features
- Microsoft.Identity.Web token acquisition now provides an extensibility mechanism to enable non-standard features. For details, see [#2975](https://github.com/AzureAD/microsoft-identity-web/issues/2975)

### Fundamentals
- Split DownstreamApi methods between AoT compatible and incompatible methods by @SaurabhMSFT in https://github.com/AzureAD/microsoft-identity-web/pull/3090
- ASP.NET Core (and other) cross-link updates by @guardrex in https://github.com/AzureAD/microsoft-identity-web/pull/3096. Thank you!
- Onboarded to Threading Analyzers. For details, see [#3052](https://github.com/AzureAD/microsoft-identity-web/issues/3052)
- display code coverage as PR comments
- Fix flaky EncryptionTestAsync on .NET 9.

3.2.2
=========
- Updated to Microsoft.IdentityModel.* 8.1.2
- **Breaking change** (without major version change. Sorry!)
   [ClientAssertionProviderBase.GetSignedAssertion](https://github.com/AzureAD/microsoft-identity-web/blob/195328cc509e3d964bb47f1877a8946b6f136f81/src/Microsoft.Identity.Web.Certificateless/ManagedIdentityClientAssertion.cs#L79) now takes an MSAL.NET AssertionRequestOptions and the method name has changed from `GetSignedAssertion` to `GetClientAssertionAsync`:

   ```csharp
   var m = new ManagedIdentityClientAssertion("<some client id>");
   m.GetSignedAssertion(CancellationToken.None); // this method will break on v3.2.2
   ```

3.2.1
=========
- Updated to Microsoft.IdentityModel.* 8.1.1

3.2.0
=========
- Updated to Microsoft.Identity.Abstractions 7.1.0
- Updated to Microsoft.IdentityModel.* 8.1.0
- Updated to Microsoft.Identity.Client 4.64.1
 
### New features
- In .NET 8 and above, `IDownstreamApi` overloads take a `JsonTypeInfo<T>` parameter to enable source generated JSON deserialization. See issue [#2930](https://github.com/AzureAD/microsoft-identity-web/issues/2930) for details.

### Bug fixes:
- Azure region is used while creating application keys when the TokenAcquisition service caches application objects, and the TokenAcquirerFactory caches TokenAcquirer. See [#3002](https://github.com/AzureAD/microsoft-identity-web/pull/3002) for details.
- Improved error messages for FIC. See issue [#3000](https://github.com/AzureAD/microsoft-identity-web/issues/3000) for details.

### Fundamentals:
- Improved test coverage for `GetCacheKey`. See PR [#3020](https://github.com/AzureAD/microsoft-identity-web/pull/3020) for details.
- Update to .NET 9-RC1. See issue [#3025](https://github.com/AzureAD/microsoft-identity-web/issues/3025) for details.
- Fix static analysis warnings. See PR [#3024](https://github.com/AzureAD/microsoft-identity-web/pull/3024) for details.

3.1.0
=========
- Updated to Microsoft.IdentityModel.* 8.0.2

### Security improvement:
- Id Web now uses `CaseSensitiveClaimsIdentity` by default and provides AppContextSwitches to fallback to using `ClaimsIdentity`. This means that when you loopup claims with FindFirst(), FindAll() and HasClaim(), you need to provide the right casing for the claim. See PR [#2977](https://github.com/AzureAD/microsoft-identity-web/pull/2977) for details.

### Bug fixes:
- For SN/I scenarios, Id Web's `GetTokenAcquirer` now sets `SendX5C` in particular protocols. See issue [#2887](https://github.com/AzureAD/microsoft-identity-web/issues/2887) for details.
- Fix for Instance/Tenant parsing for V2 authority (affected one Entra External IDs scenario). See PR [#2954](https://github.com/AzureAD/microsoft-identity-web/issues/2954) for details.
- Fix regex that threw a format exception: `The input string " was not in a correct format` when enabling *same-site cookie compatibility* with userAgent: "Dalvik/2.1.0 (Linux; U; Android 12; Chromecast Build/STTE.230319.008.H1). See issue [#2879](https://github.com/AzureAD/microsoft-identity-web/issues/2879) for details.
- Microsoft.Identity.Web 3.1.0 now has an upper bound set on its dependency on Microsoft.Identity.Abstractions to version 7x to avoid referencing Microsoft.Identity.Abstractions 8.0.0, which has an interface breaking change, not yet implemented in Microsoft.Identity.Web. See PR [#2962](https://github.com/AzureAD/microsoft-identity-web/pull/2962) for details.


### Fundamentals:
- Fix flakey tests: [#2972](https://github.com/AzureAD/microsoft-identity-web/pull/2972), [#2984](https://github.com/AzureAD/microsoft-identity-web/pull/2984), [#2982](https://github.com/AzureAD/microsoft-identity-web/issues/2982),
- Update to `AzureKeyVault@2` in AzureDevOps, [#2981](https://github.com/AzureAD/microsoft-identity-web/pull/2981).
- Update to .NET 9-preview7, [#2980](https://github.com/AzureAD/microsoft-identity-web/pull/2980) and [#2991](https://github.com/AzureAD/microsoft-identity-web/pull/2991).
- It's now possible to build a specific version of Microsoft.Identity.Web based on specific versions of Microsoft.IdentityModel and Microsoft.Identity.Abstractions by specifying build variables on the dotnet pack command (MicrosoftIdentityModelVersion, MicrosoftIdentityAbstractionsVersions, and MicrosoftIdentityWebVersion): [#2974](https://github.com/AzureAD/microsoft-identity-web/pull/2974), [#2990](https://github.com/AzureAD/microsoft-identity-web/pull/2990)

========

**See [rel/v2 branch changelog](https://github.com/AzureAD/microsoft-identity-web/blob/rel/v2/changelog.md#2200) for changes to all 2.x.x versions after 2.18.1.**

**The changes listed in the rel/v2 changelog are also in the 3.x.x versions of Id Web but are not listed here.**

========

3.0.1
=========
- Updated to Microsoft.IdentityModel.* 8.0.1

3.0.0
=========
### CVE package updates
[CVE-2024-30105](https://github.com/advisories/GHSA-hh2w-p6rv-4g7w)
- See PR [#2929](https://github.com/AzureAD/microsoft-identity-web/pull/2929) for details.

- Updated to Microsoft.IdentityModel.* 8.0.0, Microsoft.Identity.Lab API 1.0.2, Microsoft.Identity.Abstractions 6.0.0
- See [rel/v2 changelog](https://github.com/AzureAD/microsoft-identity-web/blob/rel/v2/changelog.md#2200) for full list of added features to 3.0.0.

### Fundamentals:
- Update lab cert and lab version. See PR [#2923](https://github.com/AzureAD/microsoft-identity-web/pull/2923) for details.

3.0.0-preview3
=========
- Updated to Microsoft.IdentityModel.* 8.0.0-preview3

3.0.0-preview2
=========
- Updated MSAL .Net to 4.61.3
- Updated Azure.Identity to 1.11.4

### New features:
- Change GetSignedAssertion public API. See issue [#2853](https://github.com/AzureAD/microsoft-identity-web/issues/2853) for details.
- Update to latest .NET 9 preview 4. See issue [#2877](https://github.com/AzureAD/microsoft-identity-web/pull/2877) for details.

### Bug Fixes
- If `Logging:LogLevel:Microsoft.Identity.Web` is assigned to `None`, no default logger is initialized and Microsoft.Identity.Web does not record any logs. See [#2816](https://github.com/AzureAD/microsoft-identity-web/pull/2816) for details.
- `GraphAuthenticationProvider` checks that the `RequestInformation.URI` is a Graph URI before appending the authorization header, resolving [#2710](https://github.com/AzureAD/microsoft-identity-web/issues/2710). See PR [#2818](https://github.com/AzureAD/microsoft-identity-web/pull/2818) for details.

3.0.0-preview1
=========
### Breaking changes
- Remove netcoreapp3.1 support, see issue [#2262](https://github.com/AzureAD/microsoft-identity-web/issues/2262) for details.
- Remove net5.0 support from Microsoft.Identity.Web.UI, see issue [#2711](https://github.com/AzureAD/microsoft-identity-web/issues/2711) for details.

### New features
- Microsoft.Identity.Web can be conditionally built on `.net9.0-preview`, see issue [#2702](https://github.com/AzureAD/microsoft-identity-web/issues/2702) for details.
- Microsoft.Identity.Web nows processes the `AcceptHeader` and `ContentType` if provided, see issue [#2806](https://github.com/AzureAD/microsoft-identity-web/issues/2806) for details.
- Target Microsoft.IdentityModel 7x in OWIN targets, see issue [#2785](https://github.com/AzureAD/microsoft-identity-web/issues/2785) for details.

2.18.1
=========
- Updated to Microsoft.IdentityModel.* 7.5.1

### Bug fix
- Fix for FIC due to appending `./default`, see issue [#2796](https://github.com/AzureAD/microsoft-identity-web/issues/2796) for details.

2.18.0
=========
- Updated to Microsoft.Identity.Abstractions 5.3.0
- Updated Azure.Security libraries to 4.6.0

### New features
- Added support for Managed Identity Federated Identity Credential. See issue [#2749](https://github.com/AzureAD/microsoft-identity-web/issues/2749) for details.
- Added support to read a section to register multiple downstream APIs. See issue [#2255](https://github.com/AzureAD/microsoft-identity-web/issues/2255) for details.

### Bug fix
- TokenAcquirer factory is now thread safe and can handle multiple azure regions. See issue [#2765](https://github.com/AzureAD/microsoft-identity-web/issues/2765) for details.

2.17.5
=========
- Updated to MSAL 4.59.1.

2.17.4
=========

### Bug fix

- Fix assertions being removed from `dict` before callback is executed in TokenAcquisition. See issue [#2734](https://github.com/AzureAD/microsoft-identity-web/issues/2734) for details.

2.17.3
=========
- Updated to Microsoft.IdentityModel.* 7.5.0

2.17.2
=========

### New features
- Added support for CIAM custom user domains. You can now use an Open ID connect authority in the "Authority" property of the configuration instead of using "Instance" and "Tenant". See issue [#2690](https://github.com/AzureAD/microsoft-identity-web/issues/2690) for details.

2.17.1
=========
- Updated to Microsoft.IdentityModel.* 7.4.0

### New features
- DownstreamApi now automatically processes claims challenge from web APIs which are CAE enabled, provided you set "ClientCapablities" : ["cp1"] in the configuation. See issue [#2550](https://github.com/AzureAD/microsoft-identity-web/pull/2550).

### Bug fixes
- Fixes the use of `ServiceDescriptor` for containers which have keyed services present. This can be an issue on .NET 8.0. See issue [#2676](https://github.com/AzureAD/microsoft-identity-web/pull/2676) for details.

### Engineering excellence
- Calls to `ConfidentialClientApplicationBuilderExtension.WithClientCredentials` are fully async. See issue [#2566](https://github.com/AzureAD/microsoft-identity-web/issues/2566) for details.

2.17.0
=========
- Updated to Microsoft.IdentityModel.* 7.3.1 and MSAL.NET 4.59.0

### New features
- Added support for Microsoft.NET.Sdk.Worker. See [Worker calling APIs](https://github.com/AzureAD/microsoft-identity-web/wiki/worker%E2%80%90app%E2%80%90calling%E2%80%90downstream%E2%80%90apis)
- Added support for Managed identity when calling a downstream API on behalf of the app. See [Calling APIs with Managed Identity](https://github.com/AzureAD/microsoft-identity-web/wiki/calling-apis-with-managed-identity) and [PR 2650](https://github.com/AzureAD/microsoft-identity-web/pull/2650). For details see [PR #2645](https://github.com/AzureAD/microsoft-identity-web/issues/2645)

### Bug fixes
- In OWIN applications, GetTokenForUserAsync now respects the ClaimsPrincipal. See issue [#2629](https://github.com/AzureAD/microsoft-identity-web/issues/2629) for details.
- After setting `AddTokenAcquisition(useSingleton:true)` to use token acquisition as a singleton, if you use `.AddMicrosoftGraph` and/or `.AddDownstreamApi` after this call,
  the GraphServiceClient and IDownstreamApis are now registered as a singleton service. For details see [PR #2645](https://github.com/AzureAD/microsoft-identity-web/issues/2645)
- Added check Against Injection Attacks. For details see [PR 2619](https://github.com/AzureAD/microsoft-identity-web/issues/2619)

### Engineering excellence
- Added a benchmark running on PR merges, available from [https://azuread.github.io/microsoft-identity-web/benchmarks](https://azuread.github.io/microsoft-identity-web/benchmarks) on GitHub pages

2.16.1
=========
- Update Microsoft.Identity.Abstractions 5.1.0 and Microsoft.IdentityModel.* 7.1.2

### Bug Fixes
- In OWIN, Id Web now respects the passed in user argument. See issue [#2585](https://github.com/AzureAD/microsoft-identity-web/issues/2585) for details.

2.16.0
=========
- Leverage IdentityModel 7.x on all .NET core frameworks.

2.15.5
=========
- Update to .NET 8 GA
- Update to Microsoft.Graph 5.34.0

### Bug Fixes
- Fixes an issue where users were not able to override ICredentialsLoader. See [#2564](https://github.com/AzureAD/microsoft-identity-web/issues/2564) for details.
- The latest patch version is no longer used in dependencies, as it made builds non-deterministic. See [#2569](https://github.com/AzureAD/microsoft-identity-web/issues/2569) for details.
- Removed dependencies that were no longer needed. See [#2577](https://github.com/AzureAD/microsoft-identity-web/issues/2577) for details.
- Fixes an issue where the build did not look up project names as package dependencies. See [#2579](https://github.com/AzureAD/microsoft-identity-web/issues/2579) for more details.

### Fundamentals
- Enable baseline package validation, see [#2572](https://github.com/AzureAD/microsoft-identity-web/issues/2572) for details.
- Improve trimmability on .NET 8, see [#2574](https://github.com/AzureAD/microsoft-identity-web/issues/2574) for details.

2.15.3
=========
- Update Azure.Identity library to 1.10.2 for CVE-2023-36414.

### Bug Fixes:
- Microsoft.Identity.Web honors the user-provided value for the cache expiry for in-memory cache. See [#2466](https://github.com/AzureAD/microsoft-identity-web/issues/2466) for details.

2.15.2
=========
- For the .NET 8 rc2 target framework, the IdentityModel dependencies have been updated to Identity.Model.*.7.0.3.

### Bug Fixes
- Fixes a regression introduced in 2.15.0 where the OnTokenValidated delegates were no longer chained with an await. See issue[#2513](https://github.com/AzureAD/microsoft-identity-web/issues/2513).

2.15.1
=========
- Updated IdentityModel dependencies to Identity.Model.*.6.33.0 for all target frameworks other than .NET 8 rc1, for which Microsoft,Identity.Web leverages Identity.Model 7.0.2

2.15.0
=========
### New features
- TokenAcquirerFactory now adds support for reading the configuration from environment variables. See issue [#2480](https://github.com/AzureAD/microsoft-identity-web/issues/2480)

#### Experimental API
(to get feedback, could change without bumping-up the major version)
- It's now possible for an application to observe the client certificate selected by Token acquirer from the ClientCredentials properties, and when the certificate is un-selected (because it's rejected by the Identity Provider, as expired, or revoked). See [Observing client certificates](https://github.com/AzureAD/microsoft-identity-web/wiki/Certificates#observing-client-certificates). PR [#2496](https://github.com/AzureAD/microsoft-identity-web/pull/2496)

### Bug Fixes
- Fixes a resiliency issue where the client certificate rotation wasn't always happening (from KeyKeyVault, or certificate store with same distinguished name). See [#2496](https://github.com/AzureAD/microsoft-identity-web/pull/2496) for details.
- In the override of AddMicrosoftIdentityWebApp taking a delegate, the delegate is now called only once (it was called twice causing the TokenValidated event to be called twice as well). Fixes [#2328](https://github.com/AzureAD/microsoft-identity-web/issues/2328)
- Fixes a regression introduced in 2.13.3, causing the configuration to not be read, when using an app builder other than the WindowsAppBuilder with AddMicrosoftIdentityWebApp/Api, unless you provided an empty authentication scheme when acquiring a token. Fixes [#2460](https://github.com/AzureAD/microsoft-identity-web/issues/2410), [#2410](https://github.com/AzureAD/microsoft-identity-web/issues/2460), [#2394](https://github.com/AzureAD/microsoft-identity-web/issues/2394)


2.14.0
=========
- Update to Abstractions 5.0.0
- Include new `OpenIdConnect` options from net 8. See PR [#2462](https://github.com/AzureAD/microsoft-identity-web/pull/2462)

### Bug Fixes
- Chain the OnMessageReceived event. See PR [#2468](https://github.com/AzureAD/microsoft-identity-web/pull/2468)

2.13.4
=========
- Update to IdentityModel 7.0.0-preview5 on .NET 8 and IdentityModel 6.32.3 for the other target frameworks.
- Update to MSAL [4.56.0](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/releases/tag/4.56.0), which now
  enables the cache synchronization by default
- Support for .NET 8 preview 7. See PR [#2430](https://github.com/AzureAD/microsoft-identity-web/pull/2430)


### Bug fixes
- In Microsoft.Identity.Web.Owin, removed un-needed reference to Microsoft.Aspnet.WebApi.HelpPage. See issue [#2417](https://github.com/AzureAD/microsoft-identity-web/issues/2417)
- Fix to accommodate for breaking change in ASP.NET Core on .NET 8 that the SecurityToken is now a JsonWebToken. See issue [#2420](https://github.com/AzureAD/microsoft-identity-web/issues/2420)
- Improved the usability of IDownstreamApi by checking all `HttpResponse` for success before returning to the caller, instead of swallowing issues. This is a change of behavior. See issue [#2426](https://github.com/AzureAD/microsoft-identity-web/issues/2426)
- Improvement/Fix of OWIN scenarios, especially the session with B2C: [#2388](https://github.com/AzureAD/microsoft-identity-web/issues/2388)
- Fix an issue with CIAM web APIs and added two CIAM test apps. See PR [#2411](https://github.com/AzureAD/microsoft-identity-web/pull/2411)
- Fix a bug that is now surfaced by the .NET 8 runtime. See issue [#2448](https://github.com/AzureAD/microsoft-identity-web/issues/2448)
- Added a lock while loading credentials. See issue [#2439](https://github.com/AzureAD/microsoft-identity-web/issues/2439)

### Fundamentals
- performance improvements: [#2414](https://github.com/AzureAD/microsoft-identity-web/pull/2414)
- Replaced Selenim with Playwright for more reliable faster UI tests. See issue [#2354](https://github.com/AzureAD/microsoft-identity-web/issues/2354)
- Added MSAL telemetry about the kind of token cache used (L1/L2). See issue [#1900](https://github.com/AzureAD/microsoft-identity-web/issues/1900)
- Resilience improvement: IdWeb now attempts to reload a certificate from its description when AAD returns "certificate revoked" error. See issue [#244](https://github.com/AzureAD/microsoft-identity-web/issues/2444)

2.13.3
=========
- Update to IdentityModel 7.0.0-preview2 on .NET 8.

### New features:
- Support langversion 11, which as fewer allocations compared to 10. See issue [#2351](https://github.com/AzureAD/microsoft-identity-web/issues/2351).
- In AspNET Core 3.1 and Net 5+, Microsoft.Identity.Web now use the DefaultTokenAcquisitionHost (the host for SDK apps) instead of the
Asp.NET Core one, when the service collection was not initialized by ASP.NET Core (that is the `IWebHostEnvironment` is not present in the collection. If you want the ASP.NET Core host, you would need to use the `WebApplication.CreateBuilder().Services` instead
of instantiating a simple service collection.
- In web APIs, `GetAuthenticationResultForUserAsync` tries to find the inbound token from `user.Identity.BootstrapContext` first (if not null), and then from the token acquisition host. This will help for non-asp.NET Core Azure functions for instance.
See issue [#2371](https://github.com/AzureAD/microsoft-identity-web/issues/2371) for details.

2.13.2
=========
### Bug fixes:
- **Fix bug found in usage of AzureAD key issuer validator,** see issue [#2323](https://github.com/AzureAD/microsoft-identity-web/issues/2323).
- **Improved performance in downstreamAPI**, see issue [#2355](https://github.com/AzureAD/microsoft-identity-web/issues/2355) for details.
- **Address duplicate cache entries,** with singleton token acquisition, which was causing much larger cache size than needed. See issue [#2349](https://github.com/AzureAD/microsoft-identity-web/issues/2349).
- **Distributed cache logger now prints correct cache entry size,** see issue [#2348](https://github.com/AzureAD/microsoft-identity-web/issues/2349)

2.13.1
=========
- Update to MSAL 4.55.0

### New Features:
- Support new AzureAD key issuer validator in AddMicrosoftIdentityWebApi by default in Owin. See [#2323](https://github.com/AzureAD/microsoft-identity-web/issues/2323) for details.

- **Microsoft.Identity.Web now supports .NET 8 with conditional compilation**, see [#2309](https://github.com/AzureAD/microsoft-identity-web/issues/2309).

2.13.0
=========
- Update to Wilson 6.32.0 and Microsoft.Identity.Abstractions 4.0.0

### New Feature:
Support new AzureAD key issuer validator in AddMicrosoftIdentityWebApi by default. See [#2323](https://github.com/AzureAD/microsoft-identity-web/issues/2323) for details.

2.12.4
==========
- fix for CVE-2023-29331 in `System.Security.Cryptography.Pkcs`

2.12.2
==========
### New Feature:
- **Id Web now supports the MS Graph v5 SDK,** see issue [#2097](https://github.com/AzureAD/microsoft-identity-web/issues/2097) for details.

2.11.1
==========
- Update to MSAL 4.54.1

### Bug Fix:
- **Fix bug with signed assertion for AKS**, see issue [#2252](https://github.com/AzureAD/microsoft-identity-web/pull/2252) for details.

2.11.0
==========
- Update to MSAL 4.54.0

### New Features
- **Id Web now supports [trimming](https://learn.microsoft.com/dotnet/core/deploying/trimming/trim-self-contained)**. See [#2210](https://github.com/AzureAD/microsoft-identity-web/pull/2210)

2.10.0
==========
- Update to Wilson 6.30.0

### New features:
- **Microsoft.Identity.Web now provides more logging in DownstreamAPI**, see [#2148](https://github.com/AzureAD/microsoft-identity-web/issues/2148) for details.
- **OBO support for composite tokens** based assertion and sub_assertion extra query parameters. See issue [#2222](https://github.com/AzureAD/microsoft-identity-web/issues/2222) for details.

### Bug fixes:
- **Fix a regex issue** relating to same site, see [#1811](https://github.com/AzureAD/microsoft-identity-web/issues/1811) for details.
- Bug fixes for CIAM support, see [#2218](https://github.com/AzureAD/microsoft-identity-web/pull/2218) for details.

2.9.0
==========
- Update to Wilson 6.29.0 and MSAL.NET 4.53.0

### Bug Fix:
- **The [ASP.NET Core regression](https://github.com/dotnet/razor/issues/7577) between .NET 5 and 6 with Razor Pages**, is now addressed with Microsoft.Identity.Web.UI targeting .NET 5 until a more permanent solution is found. See issues [#2111](https://github.com/AzureAD/microsoft-identity-web/issues/2111), [#2095](https://github.com/AzureAD/microsoft-identity-web/issues/2095) and [#2183](https://github.com/AzureAD/microsoft-identity-web/issues/2183) for details.

2.8.0
==========
### New features:
- ID Web works with Authority in place of Tenant ID and Domain. See [#2160](https://github.com/AzureAD/microsoft-identity-web/pull/2160)
- ID Web now supports CIAM authorities.
- Abstractions is now updated to version 3.1.0
### Bug fixes:
- Fixed a bug causing ClaimsIdentity.RoleClaimType to always be "roles" when using App Service Authentication. See [#2166](https://github.com/AzureAD/microsoft-identity-web/pull/2166)

2.7.0
==========
### New Feature:
- **`MicrosoftIdentityAppCallsWebApiAuthenticationBuilder` is now available on netstandard2.0**
- **Id Web now supports expressing the cache key used for serializing/deserializing**. See [#2156](https://github.com/AzureAD/microsoft-identity-web/pull/2156)

### Bug Fixes:
- Make `GetClientAssertion` protected.

2.6.1
==========
- Update to Wilson 6.27.0 and MSAL.NET 4.51.0

### New Features:
- **`GetClientAssertion` is now public, which enables inheritance of `ClientAssertionProviderBase`**. See [PR](https://github.com/AzureAD/microsoft-identity-web/pull/2112) for details.
- **Id Web now uses `TryAdd` instead of `Add` in the InMemory and Distributed caches,** this is to not overwrite previously added caches. See [issue](https://github.com/AzureAD/microsoft-identity-web/issues/2090) for details.
- **Id Web now supports MsAuth10ATPop**. See [PR](https://github.com/AzureAD/microsoft-identity-web/pull/2109) for details.

### Bug Fixes:
- **Fix a regression from v1.16.x to v2.5.0 with auth code redemption** when the `ResponseType == "code"`. See issue [#2096](https://github.com/AzureAD/microsoft-identity-web/issues/2096) for details.

### Fundamentals:
- Address compliance and build issues: [#2113](https://github.com/AzureAD/microsoft-identity-web/issues/2113), [#2116](https://github.com/AzureAD/microsoft-identity-web/issues/2116), [#2120](https://github.com/AzureAD/microsoft-identity-web/issues/2120), [#2121](https://github.com/AzureAD/microsoft-identity-web/issues/2121), [#2122](https://github.com/AzureAD/microsoft-identity-web/issues/2122), [#2128](https://github.com/AzureAD/microsoft-identity-web/issues/2128), [#2125](https://github.com/AzureAD/microsoft-identity-web/issues/2125), and [#2137](https://github.com/AzureAD/microsoft-identity-web/issues/2137).

2.5.0
==========
- Make ClientAssertion public, see [for details](https://github.com/AzureAD/microsoft-identity-web/pull/2079).

2.4.0
==========
- Fix for #2035

2.3.0
==========
- TokenAcquirerFactory.GetDefaultInstance now takes the default configuration section `AzureAd` from where to get the application configuration.

2.2.0
==========
- Re-add netcoreapp3.1 target framework.
- Update to Microsoft.Identity.Abstractions 2.0.1 which includes API change moving from `IDownstreamRestApi` to `IDownstreamApi`.

2.1.0
==========
[Id Web v2.1.0](https://github.com/AzureAD/microsoft-identity-web/wiki/v2.0) brings a varity of new higher-level APIs, including support for .NET Framework (Owin), Daemon scenarios, and the new DownstreamRestApi.

2.0.8-preview
==========
- Update [Microsoft.Identity.Abstractions 1.0.5-preview](https://github.com/AzureAD/microsoft-identity-abstractions-for-dotnet/releases/tag/1.0.5-preview), which has breaking changes.

2.0.7-preview
==========
- Use ConcurrentDictionary for MergedOptions to resolve [#1957](https://github.com/AzureAD/microsoft-identity-web/issues/1957)

1.25.10
==========
- Merge the PR for #1957.
- Update to Wilson 6.25.1

1.25.9
==========
Use ConcurrentDictionary for MergedOptions to resolve [#1957](https://github.com/AzureAD/microsoft-identity-web/issues/1957)

2.0.6-preview
==========
### New Feature:
- Enable using the TokenAcquireFactory default instance from anywhere in an ASP.NET Core application [#1958](https://github.com/AzureAD/microsoft-identity-web/pull/1958)

### Bug Fixes:
- Fixes a race condition only present in .NET 7 - [#1957](https://github.com/AzureAD/microsoft-identity-web/issues/1957)
- Fix from @rvplauborg to DownstreamWebApiOptions.Clone, which was missing two properties. [#1970](https://github.com/AzureAD/microsoft-identity-web/issues/1970)
- Updates to OWIN and 1P extensibility

1.25.8
==========
### Bug Fix:
- Fix from @rvplauborg to DownstreamWebApiOptions.Clone, which was missing two properties. [#1970](https://github.com/AzureAD/microsoft-identity-web/issues/1970)

1.25.7
==========
### Bug Fix:
- Fixes a race condition only present in .NET 7 - [#1957](https://github.com/AzureAD/microsoft-identity-web/issues/1957)

1.25.6
==========
### Bug Fix:
- Fixes a race condition only present in .NET 7 - [#1957](https://github.com/AzureAD/microsoft-identity-web/issues/1957)

1.25.5
==========
- Update to latest IdentityModel 6.25.0

2.0.4-preview
==========
- Fix Component Governance alerts due to dependent packages. CVE-2022-1941 in Google.Protobuf and CVE-2022-34716 for netcoreapp3.1, cve-2022-29117 for OWIN and cve-2021-24112 for data protection.

### New Features:
- Add support for [private keys in certificates](https://github.com/AzureAD/microsoft-identity-web/pull/1923).

### Bug Fix:
- [#749](https://github.com/AzureAD/microsoft-identity-web/issues/749)

### Perf improvements:
- [Use Throws.cs from R9](https://github.com/AzureAD/microsoft-identity-web/pull/1928), [use high-perf logging for new log messages](https://github.com/AzureAD/microsoft-identity-web/pull/1927), [take suggestions from R9 analyzers](https://github.com/AzureAD/microsoft-identity-web/pull/1924).

2.0.3-preview
==========
### New Features:
- Leverage new [Microsoft.Identity.Abstractions](https://github.com/AzureAD/microsoft-identity-abstractions-for-dotnet) library, version 1.0.0-preview.

### Bug fixes:
- Bug fixes in the credential loader to use the cached value and make `LoadCredentialsIfNeeded` public.
- Integrate `TokenAcquirerFactory` with ASP NET core.
- Add `ClientSecret` to Owin config #1911.
- Finish the E2E for Owin.

2.0.2-preview
==========
### New Features:
- Support for Proof-of-possession (PoP) as introduced by MSAL.NET 4.47.2.
- Support for .NET 6.

Leverages new [Microsoft.Identity.Abstractions](https://github.com/AzureAD/microsoft-identity-abstractions-for-dotnet) repo.

2.0.0-preview
==========
Detailed released notes [here](https://github.com/AzureAD/microsoft-identity-web/wiki/v2.0).

1.25.4
==========
- Fix Component Governance alerts due to dependent packages. CVE-2022-1941 in Google.Protobuf, CVE-2022-34716 for netcoreapp3.1, CVE-2021-24112 in System.Drawing.Common.

### Bug Fix:
- [#749](https://github.com/AzureAD/microsoft-identity-web/issues/749)

1.25.3
==========
- Update to latest IdentityModel 6.23.1, which has 20% perf improvements.

1.25.2
==========
- Fix Component Governance issues due to dependent packages. CVE-2022-34716 - in DataProtection 5.0.8

1.25.1
==========
### New Features:
**Microsoft.Identity.Web now surfaces the Microsoft.IdentityModel.* logs via the `IIdentityLogger`**. Developers will see an increase in logging, with insight into the request validation logs, especially for web APIs. See issue [#1730](https://github.com/AzureAD/microsoft-identity-web/issues/1730) for details.

### Bug Fixes:
**Regression fix where `AddMicrosoftIdentityUserAuthenticationHandler` needs a scoped service, not a singleton**. See issue [#1757](https://github.com/AzureAD/microsoft-identity-web/issues/1757) for details.

1.25.0
==========
### New Features:
**Microsoft.Identity.Web now supports checking for scopes or app permissions,** via the `RequestedScopeOrAppPermissionAttribute`. See issue [#1641](https://github.com/AzureAD/microsoft-identity-web/issues/1641) for details.

**Extend TokenAcquisitionTokenCredential concept to support tokens as app**. See issue [#1723](https://github.com/AzureAD/microsoft-identity-web/issues/1723) for details.

### Bug Fixes:
**IJwtBearerMiddlewareDiagnostics is now transient and not a singleton**. See issue [#1710](https://github.com/AzureAD/microsoft-identity-web/issues/1710) for details.

**In web API scenario, use the `tid` claim of the incoming assertion, unless overridden**. See issue [#1738](https://github.com/AzureAD/microsoft-identity-web/issues/1738) for details.

1.24.1
==========
### Bug Fixes:
**Microsoft.Identity.Web now returns `TokenValidatedContext.Fail` instead of throwing `UnauthorizedAccessException` in case of missing roles or scopes**, which enables a better developer experience. See issue [#1716](https://github.com/AzureAD/microsoft-identity-web/issues/1716) for details.

1.24.0
==========
Update to Microsoft.IdentityModel 6.17.0.

### New Features:
**Preview only. Support cert-less authentication**. See issues [#1591](https://github.com/AzureAD/microsoft-identity-web/issues/1591) and [#1699](https://github.com/AzureAD/microsoft-identity-web/issues/1699) for details.

**Improved support for inheriting/customizing `MicrosoftIdentity*AuthenticationHandler`**. See issue [#1667](https://github.com/AzureAD/microsoft-identity-web/issues/1667) for details.

### Bug Fixes:
**Fix a regression in ScopeAuthorizationHandler**. See issue [#1707](https://github.com/AzureAD/microsoft-identity-web/issues/1707) for details.

**Fix null ref in merged options and log the AuthenticationScheme that was used**. See issues [#1440](https://github.com/AzureAD/microsoft-identity-web/issues/1440) and [#1443](https://github.com/AzureAD/microsoft-identity-web/issues/1443) for details.

**Fix xml parameter description**. See issue [#1677](https://github.com/AzureAD/microsoft-identity-web/issues/1677) for details.

**Fix reading environment variable in app service auth**. See issue [#1506](https://github.com/AzureAD/microsoft-identity-web/issues/1506) for details.

**Fix error message in DefaultCertficateLoader**. See issue [#1702](https://github.com/AzureAD/microsoft-identity-web/issues/1702) for details.

1.23.1
==========
Update to MSAL.NET 4.42.0.

### Bug Fixes:
**Microsoft.Identity.Web.TokenCache now throws an actionable error message when the L2 cache deserialization fails**, which can happen when the encrypt key of a shared distributed cache are different on different machines. See issues [#1643](https://github.com/AzureAD/microsoft-identity-web/issues/1643) and [MSAL issue 3162](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/issues/3162) for details.

**Fix a null reference when using ITokenAcquisition in a background callback in a web wepp**. See issue [#1656](https://github.com/AzureAD/microsoft-identity-web/issues/1656) for details.

1.23.0
==========
Update to MSAL.NET 4.41.0.

### New Features:
**Microsoft Identity Web now supports hybrid SPA**. See issue [#1528](https://github.com/AzureAD/microsoft-identity-web/issues/1528) for details.

1.22.3
==========
### Bug Fixes:
**Fix a null reference when the web API is initialized with delegates and called from an event handler, without configuration**. See issues [#1615](https://github.com/AzureAD/microsoft-identity-web/issues/1615) and [#1602](https://github.com/AzureAD/microsoft-identity-web/issues/1602) for details.

1.22.2
==========
Update to Microsoft.IdentityModel 6.15.1.

### Bug Fixes:
**Microsoft.Identity.Web now also checks the `data.RequiredScopesConfigurationKey` when setting the `RequiredScope(RequiredScopesConfigurationKey = "AzureAd:Scopes")` attribute**. See issue [#1600](https://github.com/AzureAD/microsoft-identity-web/issues/1600) for details.

**Fix issue around user assigned managed identity when loading KeyVault certificates**. See issue [#1598](https://github.com/AzureAD/microsoft-identity-web/issues/1598) for details.

1.22.1
==========
Update to MSAL.NET 4.40.0.

1.22.0
==========
### New Features:
**Microsoft Identity Web, as a proof of concept, supports certificate-less auth using Managed Service Identity (MSI)**. See issue [#1585](https://github.com/AzureAD/microsoft-identity-web/issues/1585) for details.

**Microsoft Identity Web now allows you set the request headers for the IDownstreamWebAPI**. See issues [#1063](https://github.com/AzureAD/microsoft-identity-web/issues/1063) and [#891](https://github.com/AzureAD/microsoft-identity-web/issues/891) for details.

**Microsoft.Identity.Web.TokenCache exposes a boolean `EnableAsyncL2Write` as part of the `MsalDistributedTokenCacheAdapterOptions`**, which enables you to do async writes (fire and forget) to the L2 cache. See issue [#1047](https://github.com/AzureAD/microsoft-identity-web/issues/1047) and [#1526](https://github.com/AzureAD/microsoft-identity-web/issues/1526) for details.

### Bug Fixes:
**When integrating with the MISE pipeline, client certificates are now taken into account when calling downstream APIs in controllers**. See issue [#1583](https://github.com/AzureAD/microsoft-identity-web/issues/1583) for details.

**When using the L1/L2 cache, the L2 eviction is now based on the token expiration value from MSAL.NET**, similar to what is done with the L1 eviction. See issue [#1566](https://github.com/AzureAD/microsoft-identity-web/issues/1566) for details.

### Compliance:
**Add an SBOM generate to release builds**. See issue [#1546](https://github.com/AzureAD/microsoft-identity-web/issues/1546) for details.

1.21.1
==========
Update to Microsoft.Graph 4.11.0, Microsoft.Graph.Beta 4.22.0-preview, MSAL.NET 4.39.0, Microsoft.IdentityModel 6.15.0.

1.21.0
==========
Update to Microsoft.Graph 4.10.0, Microsoft.Graph.Beta 4.20.0-preview, MSAL.NET 4.38.0

### New Features:
**Microsoft.Identity.Web now supports a long running process in web APIs**, by leveraging new APIs in MSAL.NET 4.38.0. See the [Long running process](https://github.com/AzureAD/microsoft-identity-web/wiki/get-token-in-event-handler) article and issue [#1414](https://github.com/AzureAD/microsoft-identity-web/issues/1414) for details.

### Bug Fixes:
**Honor `TenantId` in `.WithAppOnly()`**. See issue [#1536](https://github.com/AzureAD/microsoft-identity-web/issues/1536) for details.

**Azure Region not prepended to the endpoint**, have fixed a regression in the `MergedOptions`. See issue [#1535](https://github.com/AzureAD/microsoft-identity-web/issues/1535) for details.

**Update `Microsoft.AspNetCore.Authentication.JwtBearer` to 5.0.12**, due to security vulnerability in previous version. See issue [#1532](https://github.com/AzureAD/microsoft-identity-web/issues/1532) for details.

1.20.0
==========
Update to Microsoft.Graph 4.9.0, Microsoft.Graph.Beta 4.19.0-preview, Microsoft.IdentityModel 6.14.1.

### New Features:
**Microsoft.Identity.Web.TokenCache now offers the possiblity of defining MemoryCacheOptions**, such as eviction and size limit options with the InMemoryCache for .NET Framework. See issue [#1521](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/pull/1521) for details.

### Bug Fixes:
**Bug fix in M.IM.Validators when dealing with multiple auth schemes**. See [release notes](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/releases/tag/6.14.1) for details.

1.19.0
==========
Update to Microsoft.Graph 4.8.0, Microsoft.Graph.Beta 4.18.0-preview, Microsoft.IdentityModel 6.14, and MSAL.NET 4.37.0.

### New Features:
**A new assembly, [Microsoft.IdentityModel.Validators](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/tree/dev/src/Microsoft.IdentityModel.Validators), is now leveraged in Microsoft.Identity.Web as the AadIssuerValidator. It provides an issuer validator for the Microsoft identity platform (AAD and AAD B2C)**, working for single and multi-tenant applications and v1 and v2 token types. See [Identity.Model](https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet/pull/1736) and [#1487](https://github.com/AzureAD/microsoft-identity-web/issues/1487). The `MicrosoftIdentityIssuerValidatorFactory` is still in Microsoft.Identity.Web and leverages this new Identity.Model library

**Microsoft.Identity.Web now supports authentication handlers other than JwtBearer,** and the token acquisition in web API understands a higher level abstraction of [SecurityToken](https://learn.microsoft.com/dotnet/api/microsoft.identitymodel.tokens.securitytoken?view=azure-dotnet), not only `JwtSecurityToken` . See [#1498](https://github.com/AzureAD/microsoft-identity-web/pull/1498).

### Bug Fixes:
**Make `Certificate` in `CertificateDescription.cs` `protected internal`.** See [#1484](https://github.com/AzureAD/microsoft-identity-web/pull/1484).

1.19.0-preview
==========
**This preview release contains a preview version of MSAL.NET, 4.37.0-preview,** which includes token cache improvements. The `.AddMemoryCache` should now be much faster, but the memory is not bounded, nor does it have any eviction policies, so not recommended for use in production if user flows are involved (`GetTokenForUser`). Once MSAL.NET releases 4.37.0, Microsoft.Identity.Web will release an out of preview version as well.

1.18.0
==========
Update to Microsoft.Graph 4.6.0, Microsoft.Graph.Beta 4.14.0-preview, and MSAL.NET 4.36.2.

### New Features:
**Change RequiredScope to be based on policies and not filters**. This enables new scenarios that do not rely on MVC filters. See issue [#1002](https://github.com/AzureAD/microsoft-identity-web/issues/1002) for details.

### Bug Fixes:
**Allow customizing the UI processing by decoupling the `Microsoft.Identity.Web` and `Microsoft.Identity.Web.Ui` packages**. See issue [#1034](https://github.com/AzureAD/microsoft-identity-web/issues/1034) for details.

**Use `backup authentication system` in docs and comments** instead of CCS. See issue [#1464](https://github.com/AzureAD/microsoft-identity-web/issues/1464) for details.

1.17.0
==========
**Microsoft.Identity.Web now provides two additional NuGet packages: Microsoft.Identity.Web.TokenCache and Microsoft.Identity.Web.Certificate**. These packages are for ASP.NET Framework and .NET Core apps who want to use the token cache serializers and/or the certificate loader, but do not want all the dependencies brought by the full Microsoft.Identity.Web package. If you are on ASP.NET Core, continue to use Microsoft.Identity.Web. See issue [#1431](https://github.com/AzureAD/microsoft-identity-web/issues/1431) for details.

1.16.1
==========
Update to Microsoft.Graph 4.4.0, Microsoft.Graph.Beta 4.11.0-preview, and MSAL.NET 4.36.0.

### Bug Fixes:
**Handle a `SuggestedCacheExpiry` in the past**. See issue [#1419](https://github.com/AzureAD/microsoft-identity-web/issues/1419) for details.

**Fix a `NullReferenceException` when calling `GetTokenForApp` from an anonymous controller**. See issues [#1372](https://github.com/AzureAD/microsoft-identity-web/issues/1372) and [#1348](https://github.com/AzureAD/microsoft-identity-web/issues/1348) for details.

1.16.0
==========
Update to IdentityModel 6.* and Microsoft.Graph 4.2.0 and Microsoft.Graph.Beta 4.7.0-preview.

### New Features:
**The `MsalDistributedTokenCacheAdapterOptions` now expose a boolean `DisableL1Cache`**, which will bypass the InMemory (L1) cache and only use the Distributed cache. See issue (#1388)[https://github.com/AzureAD/microsoft-identity-web/issues/1388] for details.

**When using ASP.NET Individual auth, Microsoft Identity Web provides an overload to define the `DisplayName` of the Identity Provider**. See issue [#808](https://github.com/AzureAD/microsoft-identity-web/issues/808) for details.

### Bug Fixes:
**In .NET Framework, when recreating the CCA each time, the cache is not hit**. Now the ServiceProvider for the InMemory or Distributed cache is not instantiated each time. See issue [#1390](https://github.com/AzureAD/microsoft-identity-web/issues/1390) for details.

**The NonceCookie and CorrelationCookie configurations are now hooked up correctly in Microsoft Identity Web**. See issue [#1262](https://github.com/AzureAD/microsoft-identity-web/issues/1262) for details.

**Fix a transitive `ArgumentException` when adding a preexisting key in the Temp Data**. See PR [#1382](https://github.com/AzureAD/microsoft-identity-web/pull/1382) for details.

**Fix a `KeyNotFoundException` when calling `WithAppOnly()`**. See issue [#1365](https://github.com/AzureAD/microsoft-identity-web/pull/1365) and PR [#1377](https://github.com/AzureAD/microsoft-identity-web/pull/1377/files) for details.

**Remove `context.Success()` in the web API so that further middleware processing can occur**. See issue [#929](https://github.com/AzureAD/microsoft-identity-web/issues/929) for details.

1.15.2
==========
Update to the latest version of MSAL .NET (4.35.1).

### Bug Fixes:
**Use `CreateAuthorizationHeader()` for GraphClientService requests,** which enables support for other schemes, like PoP. See issue (#1355)[https://github.com/AzureAD/microsoft-identity-web/issues/1355] for details.

**Fix NullReferenceException when customer invokes `OnTokenValidated`**. Microsoft Identity Web now processes the custom `OnTokenValidated` after setting the OBO token. See issue [#1348](https://github.com/AzureAD/microsoft-identity-web/issues/1348) for details.

1.15.1
==========
### Bug Fixes:
**Add `EnableCacheSynchronization` to merged options**. See issue [#1345](https://github.com/AzureAD/microsoft-identity-web/issues/1345).

1.15.0
==========
### New Features:
**Microsoft Identity Web now provides a token cache encryption strategy for the Distributed token cache**. See issue [#1044](https://github.com/AzureAD/microsoft-identity-web/issues/1044) for details.

**Microsoft Identity Web now provides a DelegatingHandler which uses `ITokenAcquisition` to get a token and inject it in the Authorization HTTP headers**. See issue [#1131](https://github.com/AzureAD/microsoft-identity-web/issues/1131) for details.

### Bug Fixes:
**Update XML comment and link**. See issues [#1325](https://github.com/AzureAD/microsoft-identity-web/issues/1325) and [#1322](https://github.com/AzureAD/microsoft-identity-web/issues/1322).

**Update the backup authentication system routing implementation to remove technical debt**. See issue [#1303](https://github.com/AzureAD/microsoft-identity-web/issues/1303).

1.14.1
==========
### New Features:
**Use the `SuggestedCacheKeyExpiry` provided in MSAL.NET 4.34.0 to optimize cache eviction in the app token cache**. See issue [#1304](https://github.com/AzureAD/microsoft-identity-web/issues/1304) for details.

### Bug Fixes:
**Fix an issue with issuer validation with v1 tokens using `/organizations`**. See issues [#1310](https://github.com/AzureAD/microsoft-identity-web/issues/1310) and [#1290](https://github.com/AzureAD/microsoft-identity-web/issues/1290).

**Deterministic builds are now enabled on Azure DevOps**. See issue [#1308](https://github.com/AzureAD/microsoft-identity-web/issues/1308).

**Fix `MergedOption` to merge the scopes**. See issue [#1296](https://github.com/AzureAD/microsoft-identity-web/issues/1296).

1.14.0
==========
### New Features:
**Microsoft Identity Web now provides a more simplified developer experience with the MSAL.NET token cache**, available for ASP.NET, .NET Core, or .NET Framework. See issue [#1277](https://github.com/AzureAD/microsoft-identity-web/issues/1277) for details.

**Microsoft Identity Web supports, out of the box, the AAD backup authentication system which operates as an AAD backup**, by sending a routing hint to the /authorize and /token endpoints. See issue [#1146](https://github.com/AzureAD/microsoft-identity-web/issues/1146) for details.

### Bug Fixes:
**Fix isue regarding specifying multiple decryption certificates**. See issue [#1243](https://github.com/AzureAD/microsoft-identity-web/issues/1243) for details.

1.13.1
==========
### Bug Fixes:
**Fixes a regression that was introduced with the multi-scheme work** where the `LegacyCacheCompatibilityEnabled` value was taken from the `ConfidentialClientApplicationOptions` (default true), instead of the `MicrosoftIdentityOptions` (default false). See issue [#1268](https://github.com/AzureAD/microsoft-identity-web/issues/1268) for details.

1.13.0
==========
### New Features:
**Microsoft Identity Web now supports the CancellationToken**, in the Distributed and Session cache adapters and in the `TokenAcquisitionOptions` for the calls to MSAL.NET. See issue [#1239](https://github.com/AzureAD/microsoft-identity-web/issues/1239) for details.

### Bug Fixes:
**The order of the LogLevel in TokenAcquisition did not correctly honor the nested log settings**. See issue [#1250](https://github.com/AzureAD/microsoft-identity-web/issues/1250) for details.

**Fix a bug with certificate rotation and not pass a null certificate value to Microsoft.IdentityModel**. See issue [#1243](https://github.com/AzureAD/microsoft-identity-web/issues/1243) for details.

**When using EasyAuth, fix case insensitivity when specifying the default provider**. See issue [#1163](https://github.com/AzureAD/microsoft-identity-web/issues/1163) for details.

**EasyAuth took a breaking change by not adding the logout path environment variable**, the logout error with EasyAuth v2 is fixed. See issue [#1234](https://github.com/AzureAD/microsoft-identity-web/issues/1234) for details.

**Microsoft Identity Web now uses the `/.well-known/openid-configuration` endpoint to determine the issuer values**. Now the different clouds work as well. See issue [#1167](https://github.com/AzureAD/microsoft-identity-web/issues/1167) for details.

**A lock in the response stream caused an exception when copying the content to a stream**. See issue [#1153](https://github.com/AzureAD/microsoft-identity-web/issues/1153) for details.

1.12.0
==========
### Bug Fixes:
**Fix issue with `RequiredScope` attribute on the Controller** when used with `RequiredScopesConfigurationKey `. See issues [#1223](https://github.com/AzureAD/microsoft-identity-web/issues/1223), [#1197](https://github.com/AzureAD/microsoft-identity-web/issues/1197), and [#1036](https://github.com/AzureAD/microsoft-identity-web/issues/1036).

**Fix `response_type` in `MergedOptions`**. Regression from 1.10 version. See [#1215](https://github.com/AzureAD/microsoft-identity-web/issues/1215) for details.

**Fix `RoleClaimType` when set as part of the `MicrosoftIdentityOptions`**. Regression from 1.10 version. See [#1218](https://github.com/AzureAD/microsoft-identity-web/issues/1218) for details.

**Microsoft Identity Web UI now displays a better error message when run in a Production environment to assist with debugging**. See issue [#1213](https://github.com/AzureAD/microsoft-identity-web/issues/1213) for details.

**Microsoft Identity Web UI now honors a local redirect URI after sign-in**. This is if you want to redirect the user to a specific page within the add. See issue [#760](https://github.com/AzureAD/microsoft-identity-web/issues/760) for details.

**Fix public API spelling of `CertificateDescription.FromStoreWithThumbprint`**. See issue [#791](https://github.com/AzureAD/microsoft-identity-web/issues/791) for details.

1.11.0
==========
### New Features:
**Microsoft Identity Web now supports multiple authentication schemes**. This means, you can have several authentication schemes in the same ASP.NET Core app. Such as two Azure AD web apps, or an Azure AD app and an Azure AD B2C app, or a web app and a web API. Basically mixing authentication schemes in the same ASP.NET Core app. See the [wiki for details and code samples](https://github.com/AzureAD/microsoft-identity-web/wiki/Multiple-Authentication-Schemes) and related issues: [#549](https://github.com/AzureAD/microsoft-identity-web/issues/549), [#429](https://github.com/AzureAD/microsoft-identity-web/issues/429), [#958](https://github.com/AzureAD/microsoft-identity-web/issues/958), [#1126](https://github.com/AzureAD/microsoft-identity-web/issues/1126), [#971](https://github.com/AzureAD/microsoft-identity-web/issues/971), [#173](https://github.com/AzureAD/microsoft-identity-web/issues/173), [#955](https://github.com/AzureAD/microsoft-identity-web/issues/955), and [#1127](https://github.com/AzureAD/microsoft-identity-web/issues/1127).

### Fundamentals:

**Microsoft Identity Web provides more logging regarding the time spent in the MSAL.NET cache**. See [logging](https://github.com/AzureAD/microsoft-identity-web/wiki/Logging) for information on setting up the logs, and use debug or trace to access the cache specific MSAL.NET logs.

1.10.0
==========
### New Features:
**Microsoft Identity Web now supports certificate rotation with the Azure KeyVault**. See issue [#956](https://github.com/AzureAD/microsoft-identity-web/issues/956) for details.

1.9.2
==========
### New Features:
**Microsoft Identity Web now includes the Proof Key for Code Exchange (PKCE) on the Authorization Code Grant to minimize authorization code interception attacks**. See issue [#470](https://github.com/AzureAD/microsoft-identity-web/issues/470) for details.

### Bug Fixes:
**Revert fix for breaking change introduced in Microsoft.IdentityModel.* version="6.9"**, which was fixed in v.6.10. See issue [#1140](https://github.com/AzureAD/microsoft-identity-web/issues/1140) for details.

**Standardize the value for `"Domain"` in `appsettings.json` of the templates**. See issue [#1148](https://github.com/AzureAD/microsoft-identity-web/issues/1148) for details.

**Enable workaround to fix regression in App Services authentication due to case sensitivity**. See issue [#1163](https://github.com/AzureAD/microsoft-identity-web/issues/1163) for details.

1.9.1
==========
### Bug Fixes:
**Microsoft.IdentityModel.* version="6.9" introduced a breaking change in the mapping of the User.Identity.Name claim**. Microsoft.Identity.Web 1.9, started leveraging Microsoft.IdentityModel 6.10 to improve resiliency. With this breaking change Microsoft Identity Web 1.9.1 has a temporary workaround in place until a new Microsoft.IdentityModel version is released with a fix. See issues [#1136](https://github.com/AzureAD/microsoft-identity-web/issues/1136) and [#1140](https://github.com/AzureAD/microsoft-identity-web/issues/1140) for details.

**Fix obsolete attribute and error message on `ReplyForbiddenWithWwwAuthenticateHeaderAsync`**. See issue [#1137](https://github.com/AzureAD/microsoft-identity-web/issues/1137) for details.

### Documentation:
**Fix Stackoverflow tags in ReadMe**. See issue [#1128](https://github.com/AzureAD/microsoft-identity-web/issues/1128).

1.9.0
==========
### New Features:
**Microsoft Identity Web now exposes a token provider that the Azure SDKs can use**. See [PR](https://github.com/AzureAD/microsoft-identity-web/pull/542) for details.

**Microsoft Identity Web now supports .NET Framework 4.6.2**. See issue [#1086](https://github.com/AzureAD/microsoft-identity-web/issues/1086).

**Microsoft Identity Web supports calls for regional STS for 1st party only**, this is due to MSAL.NET release [4.29](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/releases/tag/4.29.0), and `AzureRegion` is available via the `ConfidentialClientApplicationOptions`.

### Bug Fixes:
**Microsoft Identity Web now locks on the HttpContext, to better handle multi-threaded applications**. See issue [#1097](https://github.com/AzureAD/microsoft-identity-web/issues/1097) and [PR](https://github.com/AzureAD/microsoft-identity-web/pull/1082) and [PR](https://github.com/AzureAD/microsoft-identity-web/pull/1099).

### Fundamentals:
**Microsoft Identity Web now implements `LoggerMessage` for high performance logging**. See issue [#1105](https://github.com/AzureAD/microsoft-identity-web/issues/1105) for details.

**Performance improvements**. See PRs [#1089](https://github.com/AzureAD/microsoft-identity-web/pull/1089), [#1098](https://github.com/AzureAD/microsoft-identity-web/pull/1098), [#1092](https://github.com/AzureAD/microsoft-identity-web/pull/1092), and [#1085](https://github.com/AzureAD/microsoft-identity-web/pull/1085).

### Documentation:
**Documentation updated to show how to use `ClientCapabilities`**. See issue [#1071](https://github.com/AzureAD/microsoft-identity-web/issues/1071) and also the [wiki]( https://github.com/AzureAD/microsoft-identity-web/wiki/client-capabilities).

**Clear documentation on what is available in Microsoft Identity Web and when to use MSAL.NET, Microsoft Identity Web, or both**. See issue [#1057](https://github.com/AzureAD/microsoft-identity-web/issues/1057) and [Is MSAL.NET right for me?](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/wiki/Is-MSAL.NET-right-for-me%3F).

1.8.2
==========
Update to latest version of MSAL.NET 4.28.1.

1.8.1
==========
### Bug Fixes:
**With the L1/L2 cache updates in 1.8.0, if a cache item is found in the L1 cache, the L2 cache needs to be refreshed**. See issue [#1061](https://github.com/AzureAD/microsoft-identity-web/issues/1061) for details.

1.8.0
==========
### New Features:
**Microsoft Identity Web now provides a more sophisticated and performant L1/L2 (In Memory and Distributed) token cache**. See issue [#957](https://github.com/AzureAD/microsoft-identity-web/issues/957) for details.

**Related to the L1/L2 cache improvements, developers can determine how to proceed when the L2 (Distributed) cache fails, ex. the L2 cache is off-line**. See issue [#1042](https://github.com/AzureAD/microsoft-identity-web/issues/1042) for details.

**Related to the L1/L2 cache improvements, the `MemoryCacheOptions` are now exposed in the `MsalDistributedTokenCacheAdapterOptions` so developers can have control over the L1 (In Memory) cache, such as cache size**. See issue [#1048](https://github.com/AzureAD/microsoft-identity-web/issues/1048) for details.

**Microsoft Identity Web supports user assigned managed identity for certificate loading**. See issue [#1007](https://github.com/AzureAD/microsoft-identity-web/issues/1007) for details.

1.7.0
==========
### New Features:
**msidentity-app-sync is a command line tool that creates Microsoft identity platform applications in a tenant (AAD or B2C)** and updates the configuration code of your ASP.NET Core applications (mvc, webapp, blazorwasm, blazorwasm hosted, blazorserver). The tool can also be used to update code from an existing AAD/AAD B2C application. See https://aka.ms/msidentity-app-sync for details and [additional information on the experience in Visual Studio 16.9](https://github.com/AzureAD/microsoft-identity-web/blob/master/tools/app-provisioning-tool/vs2019-16.9-how-to-use.md). Get the tool via the [NuGet package](https://www.nuget.org/packages/msidentity-app-sync/). See issue [#954](https://github.com/AzureAD/microsoft-identity-web/issues/954), and [977](https://github.com/AzureAD/microsoft-identity-web/issues/977).

**Microsoft Identity Web now disables the ADAL cache lookup by default when calling into MSAL .NET**. If you have ADAL apps which share a cache with MSAL apps, you would want to set `LegacyCacheCompatibilityEnabled = true` in `appsettings.json`. Otherwise, there is a performance improvement when bypassing the ADAL cache lookup. See issue [#961](https://github.com/AzureAD/microsoft-identity-web/issues/961) for details.

**It's now possible to specify the X509KeyStorageFlags in the certificate description (both in the config file, or programmatically)**. This way if you want to use other storage flags than the default, it is possible.

### Bug Fixes:
**Remove obsolete attribute from `ValidateUserScopesAndAppRoles`**. See issue [#963](https://github.com/AzureAD/microsoft-identity-web/issues/963) and [#995](https://github.com/AzureAD/microsoft-identity-web/issues/995) for details.

1.6.0
==========
See [blog post](https://github.com/AzureAD/microsoft-identity-web/wiki/1.6.0) for details.

### New Features:
**Microsoft Identity Web templates now include a project template for Azure Functions**. See issue [#899](https://github.com/AzureAD/microsoft-identity-web/issues/899) for details.

**gRPC templates now include calling graph and downstream APIs**. See issue [#900](https://github.com/AzureAD/microsoft-identity-web/issues/900) for details.

**Microsoft Identity Web now exposes an AuthorizationFilter attribute to express accepted scopes on controllers, actions, or pages**. See issue [#849](https://github.com/AzureAD/microsoft-identity-web/issues/849) for details.

**When using the delegate override of `.EnableTokenAcquisitionToCallDownstreamApi`, you don't need to repeat the properties present in the Microsoft Identity Options ex. Instance, TenantId, ClientId, etc...**. See issue [#742](https://github.com/AzureAD/microsoft-identity-web/issues/742) for details.

**Microsoft Identity Web now exposes the `DefaultCertificateLoader`, which would be used when loading a certificate from a daemon application, or an ASP NET application, using MSAL .NET directly**. See issue [#952](https://github.com/AzureAD/microsoft-identity-web/issues/952) for details.

### Bug Fixes:
**Microsoft Identity Web now supports token decryption certificates rotation**. See issue [#905](https://github.com/AzureAD/microsoft-identity-web/issues/905) for details.

**Microsoft Identity Web now allows the AuthorizeForScopeAttribute to specify an alternate AuthenticationScheme**. See issue [#870](https://github.com/AzureAD/microsoft-identity-web/issues/870) for details.

1.5.1
==========
Update to the latest version of MSAL .NET (4.25), Microsoft Graph (3.22) and Microsoft Graph Beta (0.36.0-preview).

1.5.0
==========
### New Features:
**Microsoft Identity Web templates now include a project template for gRPC**. See issue [#628](https://github.com/AzureAD/microsoft-identity-web/issues/628) for details.

**Microsoft Identity Web now helps writing Azure Functions protected with Azure AD or Azure AD B2C**. See issue [#878](https://github.com/AzureAD/microsoft-identity-web/issues/878).

**The Microsoft Identity Web B2C templates now use the recommended `.b2clogin.com`** instead of `login.microsoftonline.com` by default. See issue [#792](https://github.com/AzureAD/microsoft-identity-web/issues/792) for details.

### Bug Fixes:
**In a Blazor server application, when the client app requests consent for the web API, the call would result in an infinite loop**. The consent screen is now correctly displayed. See issue [#847](https://github.com/AzureAD/microsoft-identity-web/issues/847) for details.

1.4.1
==========
### New Features:
**Microsoft Identity Web now leverages the logs available in MSAL .NET**. See the [wiki](https://github.com/AzureAD/microsoft-identity-web/wiki/Logging) for information on setting up the logs and how to enable Pii. See issue [#821](https://github.com/AzureAD/microsoft-identity-web/issues/821) for details.

1.4.0
==========
### New Features:
**Starting in MSAL .NET 4.24, the `.WithForceRefresh()` parameter is passed to the on-behalf-of call**. Microsoft Identity Web now incudes it in the on-behalf-of call. It is false by default, as part of the `TokenAcquisitionOptions`. See issue [#811](https://github.com/AzureAD/microsoft-identity-web/issues/811) for details.

**Microsoft Identity Web now exposes the generic consent handler in Razor pages and MVC controllers in addition to Blazor pages (by registering it on a `IServiceCollection`)**. See issue [#805](https://github.com/AzureAD/microsoft-identity-web/issues/805) for details.

### Bug Fixes:
**Microsoft Identity Web was validating the issuer even when `ValidateIssuer` was set to false**. This is now fixed. See issue [#797](https://github.com/AzureAD/microsoft-identity-web/issues/797) for details.

**Microsoft Identity Web now uses the redirect URI if you provide it as part of the `ConfidentialClientApplicationOptions`**. See issue [#784](https://github.com/AzureAD/microsoft-identity-web/issues/784) for details.

**Microsoft Identity Web provides a better experience for app developers who use the legacy `login.microsoftonline.com/tfp/` authority for B2C applications**. See issue [#143](https://github.com/AzureAD/microsoft-identity-web/issues/143) for details.

**A tenanted authority must be used in the acquire token for app scenario**. If `common` or `organizations` is used, Microsoft Identity Web will throw an actionable exception. See issue [#793](https://github.com/AzureAD/microsoft-identity-web/issues/793) for details.

**The wrong constant values were used for LoginHint and DomainHint**. See issue [798](https://github.com/AzureAD/microsoft-identity-web/issues/798) and [PR](https://github.com/AzureAD/microsoft-identity-web/pull/812) for details.

**Microsoft Identity Web now supports individual auth with AAD external providers**. To enable this, you can now specify a null cookie scheme in `AddMicrosoftIdentityWebApp`. See issue [#133](https://github.com/AzureAD/microsoft-identity-web/issues/133) and issue [#809](https://github.com/AzureAD/microsoft-identity-web/issues/809).

1.3.0
==========
### New Features:
**Microsoft Identity Web now exposes token cache adapters for Memory and IDistributedCache for .NET 4.7.2**, so ASP .NET MVC developers can leverage the serializers. See issue [#741](https://github.com/AzureAD/microsoft-identity-web/issues/741) for details.

### Bug Fixes:
**Microsoft Identity Web now guards against an authority ending with `//`**. See issue [#747](https://github.com/AzureAD/microsoft-identity-web/issues/747) for details.

**During AJAX calls, Microsoft Identity Web ensures the redirect URI is a local redirect URI**. See issue [#746](https://github.com/AzureAD/microsoft-identity-web/issues/746).

**KeyVault flags are now included in the private key path for certificate fetching**. See issue [#762](https://github.com/AzureAD/microsoft-identity-web/issues/762) for details.

1.2.0
==========
### New Features:
**Microsoft Identity Web now supports App Services Authentication with Azure AD**. See https://aka.ms/ms-id-web/AppServicesAuth and issue [#8](https://github.com/AzureAD/microsoft-identity-web/issues/8) for details.

**Microsoft Identity Web now enables the usage of the `GraphServiceClient` to call the Graph APIs with app only permissions**. See https://aka.ms/ms-id-web/microsoftGraph and issue [#654](https://github.com/AzureAD/microsoft-identity-web/issues/654) for details.

**Microsoft Identity Web now supports a variety of generic extension methods for use with the downstream web API calls**. See issue [#537](https://github.com/AzureAD/microsoft-identity-web/issues/537) for details.

**To better support Conditional Access scenarios, `TokenAcquisitionOptions` now have a `Claims` property**. See issue [#677](https://github.com/AzureAD/microsoft-identity-web/issues/677) for details.

**Using AJAX to make calls to a .NET Core application is now possible with Microsoft Identity Web**. See issues [#642](https://github.com/AzureAD/microsoft-identity-web/issues/642) and [#603](https://github.com/AzureAD/microsoft-identity-web/issues/603).

**In order to enable web APIs called by daemon applications to handle tokens without a roles claim, Microsoft Identity Web now exposes a boolean property in `MicrosoftIdentityOptions`**. See issue [#707](https://github.com/AzureAD/microsoft-identity-web/issues/707) for details.

### Bug Fixes:
**The Microsoft.Identity.Web.UI DLL now includes strong name validation**. See issue [#682](https://github.com/AzureAD/microsoft-identity-web/issues/682).

**The `AadIssuerValidator` class no longer has a static `ConfigurationManager`, and is instead an injectable singleton**. See issue [#402](https://github.com/AzureAD/microsoft-identity-web/issues/402) for details.

**Microsoft Identity Web would try to add to the authorization header, at times, resulting in a format exception**. Now the existing header is removed and replaced with the current one. See issue [#673](https://github.com/AzureAD/microsoft-identity-web/issues/673) for details.

**In order to enable developers to use a backchannel proxy, Microsoft Identity Web now enables developers to configure the `IHttpClientFactory` to include a name option which will be passed to `CreateClient` via the `AadIssuerValidatorOptions`**. See https://aka.ms/ms-id-web/proxy and issue [#551](https://github.com/AzureAD/microsoft-identity-web/issues/551) for more details.

1.1.0
===========
### New Features:
**When using the InMemory token cache, Microsoft Identity Web enabled developers to `MemoryCacheOption`**, this can improve performance. See issue [#639](https://github.com/AzureAD/microsoft-identity-web/issues/639).

### Bug Fixes:
**The `.Clone()` in TokenValidationParameters has been removed as it is not needed**. See issue [#635](https://github.com/AzureAD/microsoft-identity-web/issues/635) for details.

**The `RequestContent` parameter in DownstreamWebApi is now being used as the `HttpRequestMessage.Content` if available**.See issue [#618](https://github.com/AzureAD/microsoft-identity-web/issues/618).

**Microsoft Identity Web now checks for the tenantId long-claim in AadIssuerValidator.GetTenantIdFromToken**. See issue [#617](https://github.com/AzureAD/microsoft-identity-web/issues/617) for details.

**In the blazorwasm-hosted templates, the Call Graph and Call Downstream Web Api options are now surfaced as separate pages and separate entries in the vertical menu**. See issue [509](https://github.com/AzureAD/microsoft-identity-web/issues/509).

**In `MicrosoftIdentityConsentAndConditionalAccessHandler.HandleException`, the redirect uri could be malformed, containing an extra `/`**. This has been fixed. See issue [#626](https://github.com/AzureAD/microsoft-identity-web/issues/626) for details.

### Fundamentals:
**Microsoft Identity Web has completed initial performance and load testing**. See [wiki article](https://github.com/AzureAD/microsoft-identity-web/wiki/performance) and issue [#88](https://github.com/AzureAD/microsoft-identity-web/issues/88) for details.

**Microsoft Identity Web dependencies are updated to the latest respective versions**. Also the blazorwasm template dependencies have been updated as well. See issues [#641](https://github.com/AzureAD/microsoft-identity-web/issues/641) and [#631](https://github.com/AzureAD/microsoft-identity-web/issues/631) for details.

1.0.0
===========
### New Features:
**Some constant values used in Microsoft Identity Web are available as public constants**. See feature request [#548](https://github.com/AzureAD/microsoft-identity-web/issues/548) for details.

**Microsoft Identity Web now sends basic telemetry data (sku and version) to AAD and AAD B2C**. See issue [#327](https://github.com/AzureAD/microsoft-identity-web/issues/327) for details.

**Implement `TokenAcquisitionOptions` which enable developers to customize the token aquisition integration with MSAL .NET**. Current options available are extra query parameters, force refresh, and correlation id. See issues [#561](https://github.com/AzureAD/microsoft-identity-web/issues/561), [#494](https://github.com/AzureAD/microsoft-identity-web/issues/494), and [#532](https://github.com/AzureAD/microsoft-identity-web/issues/532).

### Bug Fixes:
**Microsoft Identity Web now uses a scoped service for TokenAcquisitionServices when calling Microsoft Graph**. Previously a Singleton was used and this caused an infinite loop in Blazor ser_ver applications, as Blazor requires scoped services. See issues [#573](https://github.com/AzureAD/microsoft-identity-web/issues/573) and [#531](https://github.com/AzureAD/microsoft-identity-web/issues/531) for details.

**Now developers can specify the client secret in the web API scenario either in Microsoft Identity Options or in the Confidential Client Application Options**, previously it had to be set in both. See issue [#536](https://github.com/AzureAD/microsoft-identity-web/issues/536) for details.

**Web apps calling web APIs no longer require a `response_type` of `id_token`, so it no longer needs to be checked in the AAD portal app registration**. See issue [#589](https://github.com/AzureAD/microsoft-identity-web/issues/589).

### Fundamentals:
**Remove obsolete attributes for the 1.0.0 (GA) version**. See issue [#584](https://github.com/AzureAD/microsoft-identity-web/issues/584) for details.

0.4.0-preview
============
### New Features:
**`ITokenAcquisition` now exposes the `AuthenticationResult` for the user from MSAL**. See issue [#543](https://github.com/AzureAD/microsoft-identity-web/issues/543) for details.

**Now, to use Microsoft GraphServiceClient, you need to reference Microsoft.Identity.Web.MicrosoftGraph or Microsoft.Identity.Web.MicrosoftGraphBeta**. See issue [#506](https://github.com/AzureAD/microsoft-identity-web/issues/506) for details.

### Bug Fixes:
**`CallWebApiForUserAsync` handles a successful response better**. See issue [#503](https://github.com/AzureAD/microsoft-identity-web/issues/429) for details.

**Microsoft Identity Web can now handle two schemes in web APIs**. See issues [#429](https://github.com/AzureAD/microsoft-identity-web/issues/429), [#468](https://github.com/AzureAD/microsoft-identity-web/issues/468), and [#474](https://github.com/AzureAD/microsoft-identity-web/issues/474) for details.

### Fundamentals:
**Add integration test coverage for web app and web API scenarios**. Issues [#97](https://github.com/AzureAD/microsoft-identity-web/issues/97), [#95](https://github.com/AzureAD/microsoft-identity-web/issues/95), and [#102](https://github.com/AzureAD/microsoft-identity-web/issues/102).

0.3.1-preview
============
### Bug Fixes
**In B2C web app scenarios, only signing-in users, the password reset and edit profile redirects were not working**. Microsoft Identity Web now only sends the `response_type` of only `idToken` when in the web app scenario. See issue on [password reset](https://github.com/AzureAD/microsoft-identity-web/issues/467) and [edit profile](https://github.com/Azure-Samples/active-directory-aspnetcore-webapp-openidconnect-v2/issues/399) for details.

0.3.0-preview
============
### API Breaking Changes:
See https://aka.ms/ms-id-web/0.3.0-preview for more specific details.

Before | After
-- | --
services.AddMicrosoftWebAppAuthentication() | services.AddMicrosoftIdentityWebAppAuthentication()
services.AddAuthentication().AddMicrosoftWebApp() | services.AddAuthentication().AddMicrosoftIdentityWebApp()
services.AddMicrosoftWebApiAuthentication() | services.AddMicrosoftIdentityWebApiAuthentication()
services.AddAuthentication().AddMicrosoftWebApi() | services.AddAuthentication().AddMicrosoftIdentityWebApi()
services.AddAuthentication().AddMicrosoftWebApp().AddMicrosoftWebAppCallsWebApi() | services.AddAuthentication().AddMicrosoftIdentityWebApp().EnableTokenAcquisitionToCallDownstreamApi()
services.AddAuthentication().AddMicrosoftWebApi().AddMicrosoftWebApiCallsWebApi() | services.AddAuthentication().AddMicrosoftIdentityWebApi().EnableTokenAcquisitionToCallDownstreamApi()
services.AddInMemoryTokenCaches() | .EnableTokenAcquisitionToCallDownstreamApi().AddInMemoryTokenCaches()
services.AddDistributedTokenCaches() | .EnableTokenAcquisitionToCallDownstreamApi().AddDistributedTokenCaches()
services.AddSessionTokenCaches() | .EnableTokenAcquisitionToCallDownstreamApi().AddSessionTokenCaches()
services.AddMicrosoftGraph() | .EnableTokenAcquisitionToCallDownstreamApi().AddMicrosoftGraph()
services.AddDownstreamApiService() | .EnableTokenAcquisitionToCallDownstreamApi().AddDownstreamApi()

See issue [#378](https://github.com/AzureAD/microsoft-identity-web/issues/378) and the [wiki](https://github.com/AzureAD/microsoft-identity-web/wiki/0.3.0-preview) for more information on the new API.

**`AddInMemoryTokenCaches` method now accepts an optional `MsalMemoryTokenCacheOptions` delegate parameter**.  See issue for details: [#426](https://github.com/AzureAD/microsoft-identity-web/issues/426).

**`GetAccessTokenForAppAsync` method now accepts an optional `tenant` parameter**, which allows applications authorized in multiple tenants to request tokens.  See issue for details: [#413](https://github.com/AzureAD/microsoft-identity-web/issues/413).


### New Features:
**Microsoft Identity Web now provides methods that simplify calling Microsoft Graph and any downstream APIs**. See [wiki](https://github.com/AzureAD/microsoft-identity-web/wiki/0.3.0-preview) and issues for details: [#403](https://github.com/AzureAD/microsoft-identity-web/issues/403), [#427](https://github.com/AzureAD/microsoft-identity-web/issues/427).

**Project templates, samples, and dev apps were updated to use the new public API**.  See issues for details: [#453](https://github.com/AzureAD/microsoft-identity-web/issues/453), [#418](https://github.com/AzureAD/microsoft-identity-web/issues/418).

### Bug Fixes:
**Previously domain hint was added to the request only if the login hint was present also**. The presence of domain and login hints is now validated separately. See issue for details: [#415](https://github.com/AzureAD/microsoft-identity-web/issues/415).

**Fixed a `NullReferenceException` on `NavigationManager` that occurred on Blazor server with Azure SignalR when using a pre-rendering mode**. See issue for details: [#437](https://github.com/AzureAD/microsoft-identity-web/issues/437).

0.2.3-preview
============
### New features:
**`ReplyForbiddenWithWwwAuthenticateHeaderAsync` method in `ITokenAcquisition` now has an additional optional `HttpResponse` parameter**, which can be provided in cases when the current `HttpContext` is null.  See issue for details: [#414](https://github.com/AzureAD/microsoft-identity-web/issues/414).

**Enable Micorosoft.Identity.Web to work with any version of .NET 5.0** by setting dependencies version to `5.0.0-*` for `JwtBearer` and `OpenIdConnect` dependencies**. See issue for details: [#380](https://github.com/AzureAD/microsoft-identity-web/issues/380).

0.2.2-preview
============
### New features:
**The `AadIssuerValidator` class is now public**. See issue for details: [#332](https://github.com/AzureAD/microsoft-identity-web/issues/332).

### Bug fixes:
**Starting in 0.2.1-preview, a `MicrosoftIdentityWebChallengeUserException` was added, but customers might use the `MsalUiRequiredException`, for instance by the Graph SDK**. See issue for details: [#398](https://github.com/AzureAD/microsoft-identity-web/issues/398).

**In a multi-tenant scenario, when calling a downstream API, Microsoft Identity Web was not returning the token for the specific tenant ID**. The correct token based on the tenant, if specified, is returned. See issues for details: [#344](https://github.com/AzureAD/microsoft-identity-web/issues/344) and [MSAL .NET](https://github.com/AzureAD/microsoft-authentication-library-for-dotnet/issues/1965).

**When the scopes provided are invalid, an exception will be thrown in addition to recording a response back to the controller**. This ensures the controller does not continue processing as authentication is not possible. See issue for details: [#389](https://github.com/AzureAD/microsoft-identity-web/issues/389).

**When calling a downstream web API, Microsoft Identity Web now checks the token from the HttpContext instead of doing an acquire token silent call.** This will save on cycles as MSAL .NET already does the necessary cache look up. See issue for details: [#381](https://github.com/AzureAD/microsoft-identity-web/issues/381).

**When validating the application roles, only the first role claim was used, which would result in a failure with multiple roles**. Microsoft Identity Web now uses all the roles and throws an exception if the roles are invalid. See issue for details: [#374](https://github.com/AzureAD/microsoft-identity-web/issues/374).

**A more descriptive exception is thrown when a B2C issuer claim contains `tfp`**. See [wiki](https://github.com/AzureAD/microsoft-identity-web/wiki/Azure-AD-B2C-issuer-claim-support) and issue for details: [#274](https://github.com/AzureAD/microsoft-identity-web/issues/274).

0.2.1-preview
============
### New features:
**Microsoft Identity Web now supports the ComponentsWebAssembly-CSharp project templates from ASP.NET Core**. See issue for details: [#320](https://github.com/AzureAD/microsoft-identity-web/issues/320).

**Microsoft Identity Web now supports the BlazorServerWeb-CSharp project templates from ASP .NET Core**. See issue for details: [#319](https://github.com/AzureAD/microsoft-identity-web/issues/319).

**When using Azure AD B2C, developers can now specify which policy/user flow to use to acquire the token**. Microsoft Identity Web now exposes a user flow parameter, which allows developers to specify the policy/user flow to use with looking for tokens in the cache. See issue for details: [#27](https://github.com/AzureAD/microsoft-identity-web/issues/27).

### Bug fixes:
**Fixes `NullReferenceException` when acquiring a user token because of a null `HttpContext`**. This applies to scenarios like server-side Blazor apps, long-running processes, daemon apps. See issues for details: [#157](https://github.com/AzureAD/microsoft-identity-web/issues/157), [#10](https://github.com/AzureAD/microsoft-identity-web/issues/10), [#38](https://github.com/AzureAD/microsoft-identity-web/issues/38).

**When encountering a challenge from a Blazor page, Microsoft Identity Web could not handle the challenge in the same way it does for an MVC or Razor page**. The challenge from a Blazor page is now handled corrected. See issue for details: [#360](https://github.com/AzureAD/microsoft-identity-web/issues/360).

**When acquiring a token for a user in a server side Blazor app, a null reference exception was encountered because the `CurrentHttpContext` was null**. Microsoft Identity Web now uses a Blazor specific class `AuthenticationStateProvider` to determine the current user. See issue for details: [#157](https://github.com/AzureAD/microsoft-identity-web/issues/157).

**In the templates, `CallWebApi` is an async method and now named accordingly, `CallWebApiAsync`**. See issue for details: [#357](https://github.com/AzureAD/microsoft-identity-web/issues/357).

**Microsoft Identity Web now creates a `HttpRequestMessage` to append the authorization header with the bearer token**. See issue for details: [350](https://github.com/AzureAD/microsoft-identity-web/issues/350).

**In the case of no authentication, the templates no longer support the usage of `--call-graph` and `--call-webapi-url`**. See issue for details: [337](https://github.com/AzureAD/microsoft-identity-web/issues/337).

**Now that Microsoft Identity Web can specify the AAD B2C tokens by user flow, the correct method, `GetAccountAsync()` can be called for confidential clients**. See issue for details: [#295](https://github.com/AzureAD/microsoft-identity-web/issues/295).

### Fundamentals:
**Microsoft Identity Web has error and log messages as constants**. See issue for details: [#261](https://github.com/AzureAD/microsoft-identity-web/issues/261).

0.2.0-preview
============
### API breaking changes:
Before | After
-- | --
services.AddSignIn() | services.AddMicrosoftWebAppAuthentication()
services.AddSignIn() | services.AddAuthentication().AddMicrosoftWebApp()
services.AddProtectedWebApi() | services.AddMicrosoftWebApiAuthentication()
services.AddProtectedWebApi() | services.AddAuthentication().AddMicrosoftWebApi()
.AddWebAppCallsProtectedWebApi() | .AddMicrosoftWebAppCallsWebApi()
.AddProtectedWebApiCallsWebApi() | .AddMicrosoftWebApiCallsWebApi()

- See the [wiki](https://aka.ms/ms-id-web/net5) for migration assistance and more information on the new API.
- Rename `MsalMemoryTokenCacheOptions.SlidingExpiration` to align with ASP.NET Core and use `AbsoluteExpirationRelativeToNow`. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/250).
- Removed the `ForceHttpsRedirectUris`, `RedirectUri`, and `PostLogoutRedirectUri` options from `MicrosoftIdentityOptions`. ASP.NET Core recommends the [following guidance](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer) on working with proxies. See [issue for more details](https://github.com/AzureAD/microsoft-identity-web/issues/223).
- Removed the `SingletonTokenAcquisition` property from `MicrosoftIdentityOptions`. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/249).
- Microsoft Identity Web now has an `MsalDistributedTokenCacheAdapterOptions` class inheriting from `DistributedCacheEntryOptions` so the token cache serialization can expose their own options. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/251).

### New Features:
**Microsoft Identity Web implements the C# 8.0 nullable standard**. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/15).

**Microsoft Identity Web now validates the app roles for a web API, for example a web API called by a daemon application**. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/131).

**Microsoft Identity Web now supports .NET 5.0**, in addition to .NET Core 3.1. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/194).

**The project templates now have an option to generate the call to a downstream web API, or a call to Microsoft Graph**. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/196).

**Microsoft Identity Web now has the ability to specify custom cookie options in the `AddMicrosoftWebApp` methods**. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/237).

### Bug Fixes:
**When accessing KeyVault, storage flags need to be used, as there is no user profile**. The correct storage flags are now used. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/219).

**Uses the recommended workaround for the clients incompatible with the `SameSite=None` cookie attribute**. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/238).

**Fixed a dependency injection anti-pattern when resolving `ITokenAcquisition`**. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/240).

**The `TokenValidationParameters` are now cloned before using**. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/241).

**Microsoft Identity Web now throws a `SecurityTokenValidationException`**, when there is an invalid audience. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/242).

**Microsoft Identity Web no longer throws an exception if the user sets the custom audiences**. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/243).

**Removed multiple calls to `HandleCodeRedemption` in `TokenAcquisition`**. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/246).

**Fixes to the `MsalSessionTokenCacheProvider`**, such as removing the static lock object and removing the session commit. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/252).

**In the `AccountController`, Microsoft Identity Web now uses `IOptions` instead of `IOptionsMonitor`**, for consistency. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/232).

**Microsoft Identity Web no longer calls the `BuildServiceProvider` in the configuration methods** and uses a more appropriate `Configure` overload that provides the required `IServiceProvider` instance. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/234).

**Microsoft Identity Web now uses the `SuggestedCacheKey`** returned in the `TokenCacheNotificationArgs` from MSAL to determine the correct cache key. This enables the removal of several lines of code and the use of the `HttpContext.User`. See issue [235](https://github.com/AzureAD/microsoft-identity-web/issues/235), [248](https://github.com/AzureAD/microsoft-identity-web/issues/248), [273](https://github.com/AzureAD/microsoft-identity-web/issues/273), and [222](https://github.com/AzureAD/microsoft-identity-web/issues/222) for details.

**Microsoft Identity Web now retrieves the `client_info` data directly from the protocol message**. See [issue for more details](https://github.com/AzureAD/microsoft-identity-web/issues/245).

0.1.5-preview
============
### New Features:
**Microsoft Identity Web supports certificates.** The developer can now use client and token decryption certificates, which can be retrieved from a variety of sources, like Azure Key Vault, certificate store, a Base54 encoded string, and more. The location of the certificate can be specified in a configuration file or programmatically. See [issue](https://github.com/AzureAD/microsoft-identity-web/issues/165) and [wiki](https://github.com/AzureAD/microsoft-identity-web/wiki/Using-certificates) for more details.

**Microsoft Identity Web now allows specifying if the x5c claim (the public key of the certificate) should be sent to the STS.** Sending the x5c enables easy certificate rollover. To enable this behavior set the `SendX5C` property in the configuration file. See [issue](https://github.com/AzureAD/microsoft-identity-web/issues/197) for more details.

**Microsoft Identity Web provides an option to force redirect URIs to use the HTTPS scheme,** which can be useful in certain scenarios, like app deployment in a container. To enable this behavior set `ForceHttpsRedirectUris` property in the configuration file. See [issue](https://github.com/AzureAD/microsoft-identity-web/issues/175) for more details.

### Bug Fixes:
**Microsoft Identity Web uses `System.Text.Json` namespace instead of `Newtonsoft.Json` for working with JSON.** See [issue](https://github.com/AzureAD/microsoft-identity-web/issues/182) for more details.

**The documentation now correctly specifies that `ClaimsPrincipalExtensions.GetNameIdentifierId` returns a `uid` claim value.** See [issue](https://github.com/AzureAD/microsoft-identity-web/issues/171) for more details.

0.1.4-preview
============
New Features:
**Microsoft Identity Web provides an option to specify if the token acquisition service should be a singleton**. See [issue for more details](https://github.com/AzureAD/microsoft-identity-web/issues/1).

Bug Fixes:
**When logging in with an unauthorized account, the user was redirected to `/Account/AccessDenied` which did not exist**. Microsoft Identity Web UI now properly sets the path on the scheme with the same name. See [issue for more details](https://github.com/AzureAD/microsoft-identity-web/issues/117).

**In the context of a guest account, Microsoft Identity Web used the `loginHint` to determine the guest account for accessing the MSAL .NET cache**. Now, Microsoft Identity Web retrieves `user_info` from the authorization server and is able to determine the unique object identifier for guest accounts. See [issue for more details](https://github.com/AzureAD/microsoft-identity-web/issues/18).

0.1.3-preview
============
New Features:
**Microsoft Identity Web now allows developers to not pass any scope value in `AddWebAppCallsProtectedWebApi`**. See [issue for more details](https://github.com/AzureAD/microsoft-identity-web/issues/14).

**When working with containers or reverse proxies, being able to specify the redirectUri and postLogoutRedirectUri is important.** Microsoft Identity Web now allows the setting of the RedirectUri and PostLogoutRedirectUri as part of the `MicrosoftIdentityOptions`. See [Issue for more details](https://github.com/AzureAD/microsoft-identity-web/issues/115).

Bug Fixes:
**The AddProtectedWebApiCallsProtectedWebApi method registers an event handler for OnTokenValidated without preserving any existing registered event handlers.** Now events are chained correctly. See [issue for details](https://github.com/AzureAD/microsoft-identity-web/issues/154).

**Depending on the endpoint, v1.0 or v2.0, and if the application is B2C or not, the default format of the `aud` value in the token will be different.** Microsoft Identity Web now looks at these parameters to validate the audience.

0.1.2-preview
============
New Features:
**Microsoft Identity Web now uses an IHttpClientFactory to implement resilient HTTP requests**. The ASP.NET Core IHttpClientFactory manages the pooling and lifetime of the underlying HttpClientMessageHandler instances, which avoids port exhaustion and common DNS problems that occur when manually managing HttpClient lifetimes. More details on this feature [here](https://github.com/AzureAD/microsoft-identity-web/issues/6).

Bug Fixes:
Performance improvement: **AadIssuerValidator class now caches the authority aliases under the correct cache key**. See [issue](https://github.com/AzureAD/microsoft-identity-web/issues/51) for more details.

**When not including the ClientSecret in appsettings.json, a null reference exception was thrown when acquiring the authorization code with MSAL.NET**. Microsoft Identity Web now checks all the required options and responds with actionable error messages if any are missing. See [issue](https://github.com/AzureAD/microsoft-identity-web/issues/66) for more details.

0.1.1-preview
============
New Features:
**Microsoft Identity Web now surfaces the ClaimConstants class**. This allows developers to build a unique ClaimsPrincipal. [See issue for more details](https://github.com/AzureAD/microsoft-identity-web/issues/100)

Bug Fixes:
**`AddSignIn()` now provides a more robust processing of authorities accepting them to end in `/` or not**. [See issue for more details](https://github.com/AzureAD/microsoft-identity-web/issues/19)

**Setting the `ValidAudiences` in `AddProtectedWebApi()` now accepts any custom audience (any string)**. [See issue for more details](https://github.com/AzureAD/microsoft-identity-web/issues/52)

0.1.0-preview
============
This is the first preview NuGet package for [Microsoft Identity Web](https://github.com/AzureAD/microsoft-identity-web/wiki).
