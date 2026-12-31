/* Copyright (c) Microsoft Corporation. All rights reserved.
 * Licensed under the MIT License. */

#ifndef MICROSOFT_IDENTITY_WEB
#define MICROSOFT_IDENTITY_WEB

/**
 * @file
 * Each complete SDK-owned validation, control, log, header or HTTP result is one allocation containing all its data.
 * Its returned pointer is the allocation base: CoTaskMemFree on Windows or free on Linux can release it directly.
 * SDK free exports, direct system deallocation and IdWeb::ResultPtr (C++) do not wipe allocation contents.
 * Never free embedded strings or bodies separately, or assume payload immediately follows the struct.
 * Use the matching SDK header and library.
 * Initialize every input field; {0} in C or {} in C++ supplies zero values and NULL pointers.
 * Supported targets use the compiler's default enum storage and structure packing.
 * Managed exceptions never unwind through the C ABI; recoverable failures return owned error results.
 * Failures in error reporting are contained: a synchronous result may be NULL or an async completion may be unavailable.
 * Callbacks must not throw. Invalid pointers, double frees and fatal runtime failures are not recoverable API errors.
 */

#include <stdint.h>

#ifndef __cplusplus
#include <stdbool.h>
#endif // __cplusplus

#if defined(_WIN32) && !defined(IDWEB_DYNAMIC_LOADING)
/** Imports an export from the Windows library; define IDWEB_DYNAMIC_LOADING for manual symbol loading. */
#define IDWEB_API __declspec(dllimport)
#else
/** Declares an export without Windows import decoration for dynamic loading or non-Windows targets. */
#define IDWEB_API
#endif // defined(_WIN32) && !defined(IDWEB_DYNAMIC_LOADING)

#ifdef _WIN32
/** Uses the Windows standard calling convention for exported functions. */
#define IDWEB_CALLTYPE __stdcall
#else
/** Uses the platform default calling convention for exported functions. */
#define IDWEB_CALLTYPE
#endif // _WIN32

#ifdef __cplusplus
extern "C" {
#endif // __cplusplus

/** Severity values matching Microsoft.Extensions.Logging.LogLevel; declaring a level does not enable its emission. */
typedef enum IdWebLogLevel
{
    IdWebLogLevelTrace = 0, /**< The most detailed diagnostic severity. */
    IdWebLogLevelDebug = 1, /**< Diagnostic information intended for development and investigation. */
    IdWebLogLevelInformation = 2, /**< Normal configuration and operation outcomes. */
    IdWebLogLevelWarning = 3, /**< An abnormal event that does not stop the current operation. */
    IdWebLogLevelError = 4, /**< A failure of the current configuration or operation. */
    IdWebLogLevelCritical = 5, /**< A catastrophic failure requiring immediate attention. */
    IdWebLogLevelNone = 6 /**< Filtering sentinel; never an emitted severity. */
} IdWebLogLevel;

/** Error code enumeration. */
typedef enum IdWebErrorCode
{
    IdWebErrorCodeNone = 0,
    IdWebErrorCodeOther = 1,
    IdWebErrorTokenNotYetValid = 2,
    IdWebErrorTokenExpired = 3,
    IdWebErrorMissingExpirationTime = 4,
    IdWebErrorNotBeforeAfterExpires = 5,
    IdWebErrorInvalidAudience = 6,
    IdWebErrorInvalidIssuer = 7,
    IdWebErrorInvalidSignature = 8,
    IdWebErrorInvalidTokenFormat = 9,
    IdWebErrorMissingSigningToken = 10,
    IdWebErrorCertificateUntrustedChain = 11,
    IdWebErrorCertificateUnknown = 12,
    IdWebErrorCertificateExpired = 13,
    IdWebErrorCertificateNotYetValid = 14,
    IdWebErrorCertificateDenied = 15,
    IdWebErrorCertificateInvalidSubject = 16
} IdWebErrorCode;

/** Owned control outcome; free the complete allocation with IdWebFreeControlResult. */
typedef struct IdWebControlResult
{
    int errorCode; /**< 0 indicates success, 1-6 metadata prefetch errors, 100 a configuration error and 200 a logging callback error. */
    const char* errorDescription; /**< Owned redacted UTF-8 explanation, or NULL; valid until the result is freed. */
} IdWebControlResult;

/** Owned log message transferred to a callback; free with IdWebFreeLogMessageCallbackContext. */
typedef struct IdWebLogMessageCallbackContext
{
    const char* message; /**< Owned zero-terminated UTF-8 text; classified values are redacted, but unclassified text may contain sensitive data. */
    IdWebLogLevel level; /**< Diagnostic severity; IdWebLogLevelNone is never emitted. */
} IdWebLogMessageCallbackContext;

/** A claim entity. */
typedef struct IdWebClaim
{
    const char* name; /**< Original JWT claim name as a zero-terminated UTF-8 string. */
    const char* value; /**< Zero-terminated UTF-8 value; repeated claims have separate entries. */
} IdWebClaim;

/** An error entry entity. */
typedef struct IdWebErrorEntry
{
    const char* errorType; /**< Optional zero-terminated UTF-8 identifier, such as an IDX code. */
    int errorCode; /**< IdWebErrorCode value. */
    const char* errorMessage; /**< Optional zero-terminated UTF-8 detail differing from the result's errorDescription. */
} IdWebErrorEntry;

/** A request header entity. */
typedef struct IdWebRequestHeader
{
    const char* name; /**< Header name as a zero-terminated UTF-8 string. */
    const char* value; /**< Header value as a zero-terminated UTF-8 string. */
} IdWebRequestHeader;

/**
 * A trusted host's request-local override. Each supplied list replaces the configured list and can widen trust.
 * A NULL list inherits the configured value; a non-NULL list with count 0 is invalid.
 * Named entries select only the first case-insensitive match for each label, in request order.
 * An unlabeled override applies to all policies and must stand alone.
 */
typedef struct IdWebInboundPolicyOverride
{
    const char* basePolicyLabel; /**< Optional zero-terminated UTF-8 policy label; NULL applies to all policies. */
    const char* const* audiences; /**< Accepted audiences as zero-terminated UTF-8 strings; NULL inherits configured audiences. */
    unsigned int audiencesCount; /**< Number of audience entries; a non-NULL array with count 0 is invalid. */
    const char* const* validTenantIds; /**< Accepted tenant IDs as zero-terminated UTF-8 strings; NULL inherits configured tenant IDs. */
    unsigned int validTenantIdsCount; /**< Number of tenant ID entries; a non-NULL array with count 0 is invalid. */
    const char* const* validApplicationIds; /**< Accepted calling application IDs as zero-terminated UTF-8 strings; NULL inherits configured application IDs. */
    unsigned int validApplicationIdsCount; /**< Number of application ID entries; a non-NULL array with count 0 is invalid. */
} IdWebInboundPolicyOverride;

/**
 * A token-validation input entity.
 * Initialize every field. Strings are zero-terminated UTF-8; arrays and strings remain host-owned.
 * Declaring request URI/method fields does not enable proof-of-possession validation.
 */
typedef struct IdWebValidationInput
{
    const char* authorizationHeader; /**< Incoming Authorization header, including the protocol prefix. */
    const char* xForwardedForHeader; /**< Optional X-Forwarded-For header as a zero-terminated UTF-8 string. */
    const char* originalUriHeader; /**< Optional original request URI as a zero-terminated UTF-8 string. */
    const char* originalMethodHeader; /**< Optional original HTTP method as a zero-terminated UTF-8 string. */
    const char* idWebCorrelationId; /**< Optional request correlation ID. */
    const IdWebRequestHeader* additionalHeaderValues; /**< Optional array of additional request headers. */
    unsigned int additionalHeaderValuesCount; /**< Number of additional request header entries. */
    const IdWebInboundPolicyOverride* inboundPolicyOverrides; /**< Optional trusted host overrides in evaluation order; NULL or a zero count means no override. */
    unsigned int inboundPolicyOverridesCount; /**< Number of inbound-policy override entries. */
} IdWebValidationInput;

/**
 * SDK-owned validation outcome, or a borrowed host-authenticated context supplied to acquisition.
 * Acquisition only parses subjectToken; it does not validate its signature, issuer, audience or expiration.
 * Free only SDK-owned results with IdWebFreeValidationResult; never free a borrowed host context with it.
 * Result strings, claims and errors share the owning allocation. Acquisition borrows inputs until submission returns.
 * Remaining reserved fields must stay NULL or zero; acquisition ignores the validation-only fields.
 * Reserved fields preserve the IdWeb result layout. Use matching IdWeb headers and binaries.
 */
typedef struct IdWebValidationResult
{
    unsigned int httpResponseStatusCode; /**< Validation status, or the host's preceding authentication status for acquisition. */
    const char* correlationId; /**< Optional preceding host correlation GUID; copied on submission. */
    const char* errorDescription; /**< Optional zero-terminated UTF-8 host authentication error description. */
    const char* wwwAuthenticate; /**< Optional zero-terminated UTF-8 host authentication WWW-Authenticate header. */
    const char* subjectToken; /**< Validated JWT on success, or a host-authenticated JWT borrowed and copied by acquisition. */
    const char* subjectTokenType; /**< Optional zero-terminated UTF-8 subject token type supplied by the host. */
    const char* reserved1; /**< Reserved; must be NULL. */
    const char* reserved2; /**< Reserved; must be NULL. */
    const char* authenticationScheme; /**< Zero-terminated UTF-8 scheme, or NULL when unavailable. */
    const IdWebClaim* subjectClaims; /**< Subject claims, or NULL. */
    unsigned int subjectClaimsCount;
    const void* reserved6; /**< Reserved opaque pointer; must be NULL. */
    unsigned int reserved7; /**< Reserved; must be 0. */
    const char* reserved8; /**< Reserved; must be NULL. */
    const void* reserved9; /**< Reserved opaque pointer; must be NULL. */
    const void* reserved10; /**< Reserved opaque pointer; must be NULL. */
    unsigned int reserved11; /**< Reserved; must be 0. */
    const void* reserved12; /**< Reserved opaque pointer; must be NULL. */
    const IdWebErrorEntry* errors; /**< Validation errors, or NULL. */
    unsigned int errorCount;
} IdWebValidationResult;

/**
 * Shared token and acquisition overrides embedded by value in each complete input.
 * Zero-initialize the input. All strings are borrowed, zero-terminated UTF-8.
 * NULL fields inherit defaults where supported.
 * Reserved fields must remain NULL or zero and are ignored.
 * The SDK copies the entire pointer graph before async submission returns.
 * The named service's RequestAppToken selects application (true) or user (false) acquisition.
 * It defaults to false, including when no service is named; user context never changes the flow.
 */
typedef struct IdWebDownstreamApiOptionsOverrides
{
    const char** scopes; /**< Borrowed scope strings; a NULL pointer or count 0 inherits named scopes. */
    unsigned int scopesCount; /**< Number of native scope entries, otherwise 1..256; ignored for a NULL pointer. Application acquisition requires one resource/.default scope. */
    const char* tenant; /**< Optional tenant GUID or DNS-name override for this request. */
    const char* claimsJson; /**< Optional URL-encoded JSON-object claims request; decoded exactly once. */
    const char* managedIdentityClientId; /**< Optional confidential-client override; requires exactly one certificate or signed client assertion. */
    const char* managedIdentityBase64encodedCertificate; /**< Optional base64 certificate with private key; never log. */
    const char* azureRegion; /**< Optional region for the overridden confidential client; requires managedIdentityClientId. */
    const char* signedClientAssertion; /**< Optional host-signed JWT; must match the selected client ID and have future exp. Can override a configured credential per request.
                                           Authenticates the application, including OBO, independently of validationResult.subjectToken.
                                           Not signature-validated or logged; the credential and its assertion are request-local. Rotation alone does not bypass the access-token cache. */
    const char* fmiPath;
    int forceRefresh; /**< Must be 0 (permit cached tokens) or 1 (force refresh). Overrides the service default. */
    const char* reserved1; /**< Reserved; must be NULL. */
    const char* reserved2; /**< Reserved; must be NULL. */
    const char* relativePath; /**< Optional HTTP path override; initial destination must remain on configured HTTPS origin without userinfo/fragment. */
    const char** reserved3; /**< Reserved; must be NULL. */
    unsigned int reserved4; /**< Reserved; must be 0. */
    const char** reserved5; /**< Reserved; must be NULL. */
    unsigned int reserved6; /**< Reserved; must be 0. */
    const char* reserved7; /**< Reserved; must be NULL. */
    const char* longRunningWebApiSessionKey;
    const char* clientAssertionClaims; /**< Optional JSON claims forwarded unchanged to IdWeb for client assertion creation. */
    const char* reserved8; /**< Reserved; must be NULL. */
} IdWebDownstreamApiOptionsOverrides, IdWebAuthorizationHeaderOptionsOverrides;

/**
 * Borrowed header request.
 * Header-only application MTLS_POP returns its binding certificate automatically.
 * Header and HTTP inputs are peers that embed the same overrides layout.
 * Their correlation IDs are request-local, not part of the shared overrides.
 */
typedef struct IdWebDownstreamAuthorizationHeaderInput
{
    const char* correlationId; /**< Optional GUID string; NULL/blank inherits valid context correlation, otherwise generates an ID. Invalid nonblank values generate a fresh ID. */
    IdWebAuthorizationHeaderOptionsOverrides overrides; /**< Embedded token/acquisition settings shared with HTTP inputs. */
} IdWebDownstreamAuthorizationHeaderInput;

/**
 * Borrowed HTTPS request for a named service with configured BaseUrl.
 * Token and acquisition settings are supplied through the embedded overrides.
 * The named service's ProtocolScheme accepts case-insensitive MTLS_POP for authenticated
 * application acquisition and MTLS for certificate-only authentication without token acquisition.
 * HTTPS redirects and timeouts follow managed HTTP-client defaults; redirects clear Authorization.
 * App-only MTLS_POP requires an acquired private-key binding certificate; the SDK retains
 * it for TLS internally. Anonymous/user-bound calls fail rather than falling back.
 * MTLS instead selects the configured application's certificate, sends no Authorization
 * header. A missing certificate fails without
 * ordinary-HTTP fallback. Certificate-related status codes 400/401/403/495/496 retry once;
 * a 401 claims retry uses the selected client and bypasses certificate-result notifications.
 */
typedef struct IdWebDownstreamApiInput
{
    const char* correlationId; /**< Optional GUID string; NULL/blank inherits valid context correlation, otherwise generates an ID. Invalid nonblank values generate a fresh ID. */
    const char* contentType; /**< Optional UTF-8 request media type; content defaults to application/json when present. */
    const char* inputBody; /**< Optional borrowed zero-terminated UTF-8 request body; NULL omits the body. */
    const char* acceptHeader; /**< Optional UTF-8 Accept header value. */
    IdWebDownstreamApiOptionsOverrides overrides; /**< Embedded token/acquisition settings; the acquired header is applied to the initial HTTP request. */
} IdWebDownstreamApiInput;

/**
 * Owned header and metadata from one acquisition; free with IdWebFreeDownstreamAuthorizationHeaderResult.
 * All non-NULL strings are UTF-8 and share the result allocation.
 * On Windows, bindingCertificate is a caller-owned duplicated PCCERT_CONTEXT.
 * Free it separately with CertFreeCertificateContext after native certificate/TLS use has finished.
 * Result disposal, operation completion and configuration retirement do not free this context.
 * On other platforms bindingCertificate is NULL; use the downstream API exports for SDK-owned mTLS HTTP.
 * Failures do not return a certificate context.
 */
typedef struct IdWebDownstreamAuthorizationHeaderResult
{
    unsigned int httpResponseStatusCode; /**< Operation status for the host response, not observed token-endpoint status; 200 on success. */
    const char* correlationId; /**< Correlation GUID for this operation. */
    const char* errorDescription; /**< Optional managed type/message; may contain sensitive provider data. */
    const char* wwwAuthenticate; /**< Owned UTF-8 header for forwarding an acquisition claims challenge upstream; NULL when absent. */
    const char* authorizationHeader; /**< Owned zero-terminated UTF-8 Bearer, PoP or MTLS_POP header on success; otherwise NULL. */
    void* bindingCertificate; /**< Optional caller-owned Windows PCCERT_CONTEXT; NULL on other platforms or when not returned. */
    const char* longRunningWebApiSessionKey; /**< Effective OBO session key, including an automatically allocated key; NULL when not applicable. Secret; never log. */
    const char* metadata; /**< Optional owned acquisition metadata JSON; format is not contractual and may contain secrets; never log. */
    const char* failureDetails; /**< Optional owned failure diagnostics JSON; NULL on success or when unavailable. Format is not contractual; may contain sensitive data. */
} IdWebDownstreamAuthorizationHeaderResult;

/**
 * Owned HTTP outcome; free the complete allocation with IdWebFreeDownstreamApiResult.
 * Non-2xx responses retain the response body when available;
 * transport/cancellation may leave response data unavailable.
 */
typedef struct IdWebDownstreamApiResult
{
    unsigned int httpResponseStatusCode; /**< Operation HTTP status, including failures before a downstream response. */
    const char* correlationId; /**< Correlation GUID for this operation. */
    const char* errorDescription; /**< Optional managed type/message or downstream error body; may contain sensitive data. */
    const char* wwwAuthenticate; /**< Owned UTF-8 acquisition challenge for forwarding upstream, or downstream challenge; NULL when absent. */
    const char* downstreamApiResult; /**< Optional owned zero-terminated UTF-8 response body. */
} IdWebDownstreamApiResult;

/**
 * Receives an SDK-owned validation result; free with IdWebFreeValidationResult.
 * Runs without facade locks or thread affinity; may reenter APIs, but must not throw or block indefinitely.
 * Keep callback code/context alive until the callback returns.
 */
typedef void (*IdWebValidationCompletionCallbackFunc)(IdWebValidationResult* idWebValidationResult, void* callerContext);

/**
 * Receives an SDK-owned control result; free with IdWebFreeControlResult.
 * Runs without facade locks or thread affinity; may reenter APIs, but must not throw or block indefinitely.
 * Keep callback code/context alive until the callback returns.
 */
typedef void (*IdWebCompletionCallbackFunc)(IdWebControlResult* idWebControlResult, void* callerContext);

/**
 * Receives exactly one owned header result on success or failure, possibly before the async export returns.
 * Runs without facade locks or thread affinity; may reenter APIs, but must not throw or block indefinitely.
 * Keep callback code/context alive through return.
 * @param idWebDownstreamAuthorizationHeaderResult Ownership transfers to the host; free with IdWebFreeDownstreamAuthorizationHeaderResult.
 * @param callerContext Unmodified host pointer supplied on submission; never freed by the facade.
 */
typedef void (*IdWebGetAuthorizationHeaderCompletionCallbackFunc)(
    IdWebDownstreamAuthorizationHeaderResult* idWebDownstreamAuthorizationHeaderResult, void* callerContext);

/**
 * Receives exactly one owned HTTP result on success or failure, possibly before the async export returns.
 * Runs without facade locks or thread affinity; may reenter APIs, but must not throw or block indefinitely.
 * Keep callback code/context alive through return.
 * @param idWebDownstreamApiResult Ownership transfers to the host; free with IdWebFreeDownstreamApiResult.
 * @param callerContext Unmodified host pointer supplied on submission; never freed by the facade.
 */
typedef void (*IdWebDownstreamApiCompletionCallbackFunc)(
    IdWebDownstreamApiResult* idWebDownstreamApiResult, void* callerContext);

/**
 * Receives an owned log message without facade locks; delivery may be concurrent. Protect managed SDK diagnostic text.
 * Must not throw or block indefinitely. Logging from the callback can invoke it recursively;
 * the host must prevent unbounded recursion.
 * Keep callback code/context alive until successful logging unassignment drains delivery.
 * @param managedContext Ownership transfers to the host; free with IdWebFreeLogMessageCallbackContext.
 * @param nativeContext Unmodified registration pointer; never freed by the facade.
 */
typedef void (*IdWebLogMessageCallbackFunc)(
    IdWebLogMessageCallbackContext* managedContext, void* nativeContext);

/**
 * Configures token validation, acquisition and downstream API calls for this process.
 * A valid configuration takes effect atomically with its own in-memory caches.
 * Operations in progress continue using the configuration they started with.
 * Error 100 means the supplied configuration was rejected. The active configuration, if any, is unchanged.
 * With PrefetchOidcMetadata enabled, this call waits for OIDC prefetch and returns its result.
 * A prefetch error means the configuration is active but metadata warm-up failed.
 * Success does not verify acquisition credentials. There is no global shutdown or reset.
 * Hosts coordinate outstanding callbacks before retiring their contexts and unregister logging separately.
 * Never FreeLibrary/dlclose an initialized Native AOT library.
 * @param configurationJson Required borrowed zero-terminated UTF-8 JSON; valid until return.
 * @param configurationSection Optional borrowed zero-terminated UTF-8 application-section name; NULL selects AzureAd.
 * @return Owned control result, or NULL if allocation fails; free with IdWebFreeControlResult.
 */
IDWEB_API const IdWebControlResult* IDWEB_CALLTYPE IdWebConfigure(const char* configurationJson, const char* configurationSection);

/**
 * Frees a complete control result allocated by this library without wiping its contents.
 * @param result Owned control result, or NULL for no action; embedded pointers must not be freed separately.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebFreeControlResult(const IdWebControlResult* result);

/**
 * Validates a token against the selected inbound policies.
 * @param input Borrowed validation input.
 * @return Owned validation result, or NULL if allocation fails; free with IdWebFreeValidationResult.
 */
IDWEB_API const IdWebValidationResult* IDWEB_CALLTYPE IdWebValidate(const IdWebValidationInput* input);

/**
 * Validates a token and delivers the result to the completion callback.
 * A missing callback is logged and no operation is started.
 * @param input Borrowed validation input.
 * @param completionCallback Required completion receiving an owned validation result, possibly NULL on allocation failure.
 * @param nativeContext Host pointer returned unchanged.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebValidateAsync(
    const IdWebValidationInput* input, IdWebValidationCompletionCallbackFunc completionCallback, void* nativeContext);

/**
 * Warms OIDC discovery and signing keys for all configured Bearer policies.
 * Completion codes: 0 success; 1 not configured; 2 missing metadata manager;
 * 3 no inbound policies; 4 timeout/cancellation; 5 retrieval failure;
 * 6 invalid policy options or unexpected failure. Free the result with IdWebFreeControlResult.
 * Cancellation is cooperative. An active HTTP request can finish after the timeout;
 * RequestOidcMetadataTimeout limits each HTTP request. A missing callback prevents submission.
 * @param timeoutInSeconds Seconds before requesting cancellation. Zero requires a warm cache.
 * @param completionCallback Required completion receiving an owned control result, possibly NULL on allocation failure.
 * @param nativeContext Host pointer returned unchanged. Keep it and the callback valid until completion.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebPrefetchOpenIdConfigurationAsync(
    unsigned int timeoutInSeconds, IdWebCompletionCallbackFunc completionCallback, void* nativeContext);

/**
 * Frees a complete SDK-owned validation result and its embedded data without wiping its contents.
 * @param result Owned SDK result or NULL; never a borrowed host context or embedded pointer.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebFreeValidationResult(const IdWebValidationResult* result);

/**
 * Acquires a token and supported Authorization header synchronously with optional host-authenticated user context.
 * Named RequestAppToken selects the flow and defaults to false (user acquisition).
 * Required OBO never falls back.
 * Header and acquisition metadata come from one acquisition. Borrowed inputs must remain readable until return.
 * @param validationResult Optional exchange context; parsed, not authenticated or decrypted by this API.
 * @param input Required header input; explicit scopes override named scopes.
 * @param downstreamApiName Optional borrowed UTF-8 entry name in DownstreamApis; NULL requires explicit scopes.
 * @return Owned header/outcome; free the complete result with IdWebFreeDownstreamAuthorizationHeaderResult.
 */
IDWEB_API const IdWebDownstreamAuthorizationHeaderResult* IDWEB_CALLTYPE IdWebGetAuthorizationHeader(
    const IdWebValidationResult* validationResult, const IdWebDownstreamAuthorizationHeaderInput* input, const char* downstreamApiName);

/**
 * Acquires a token and supported Authorization header synchronously without inbound user context.
 * Application acquisition requires a named service with RequestAppToken=true.
 * User acquisition requires an existing OBO session; otherwise it fails without fallback.
 * Borrowed inputs remain valid until return.
 * @param input Required header input with acquisition options and optional explicit scopes.
 * @param downstreamApiName Optional borrowed UTF-8 entry name in DownstreamApis; NULL requires explicit scopes.
 * @return Owned header/outcome; free with IdWebFreeDownstreamAuthorizationHeaderResult.
 */
IDWEB_API const IdWebDownstreamAuthorizationHeaderResult* IDWEB_CALLTYPE IdWebGetAuthorizationHeaderUnauthenticated(
    const IdWebDownstreamAuthorizationHeaderInput* input, const char* downstreamApiName);

/**
 * Acquires a token and synchronously calls a named HTTPS API with optional host-authenticated user context.
 * Flow follows named RequestAppToken, defaulting to false (user acquisition); required OBO never falls back.
 * HTTPS redirects and timeouts follow managed HTTP-client defaults; redirects clear Authorization.
 * Non-2xx results retain the response body when available.
 * @param validationResult Optional exchange context; parsed, not authenticated or decrypted by this API.
 * @param input Required HTTP input; all borrowed UTF-8 strings remain valid until return.
 * @param downstreamApiName Required borrowed UTF-8 DownstreamApis entry name selecting scopes and an HTTPS BaseUrl.
 * @return Owned HTTP/outcome, including UTF-8 response text; free with IdWebFreeDownstreamApiResult.
 */
IDWEB_API const IdWebDownstreamApiResult* IDWEB_CALLTYPE IdWebCallDownstreamApi(
    const IdWebValidationResult* validationResult, const IdWebDownstreamApiInput* input, const char* downstreamApiName);

/**
 * Synchronously calls a named HTTPS API without inbound user context.
 * Token acquisition requires RequestAppToken=true or an existing OBO session; missing context never selects app acquisition.
 * Services without scopes are anonymous and do not acquire a token.
 * HTTPS redirects and timeouts follow managed HTTP-client defaults; redirects clear Authorization.
 * Non-2xx results retain the response body when available.
 * @param input Required HTTP input; all borrowed UTF-8 strings remain valid until return.
 * @param downstreamApiName Required borrowed UTF-8 DownstreamApis entry name selecting scopes and an HTTPS BaseUrl.
 * @return Owned HTTP/outcome, including UTF-8 response text; free with IdWebFreeDownstreamApiResult.
 */
IDWEB_API const IdWebDownstreamApiResult* IDWEB_CALLTYPE IdWebCallDownstreamApiUnauthenticated(
    const IdWebDownstreamApiInput* input, const char* downstreamApiName);

/**
 * Submits header acquisition with optional host-authenticated user context, copying inputs before return.
 * Named RequestAppToken selects the flow and defaults to false (user acquisition); required OBO never falls back.
 * Normally completes exactly once on success or failure, possibly inline before this function returns.
 * @param validationResult Optional exchange context; parsed, not authenticated or decrypted by this API.
 * @param input Required borrowed header input; explicit scopes override named scopes.
 * @param downstreamApiName Optional borrowed UTF-8 entry name in DownstreamApis; NULL requires explicit scopes.
 * @param completionCallback Required completion receiving an independently owned header result.
 * @param nativeContext Host pointer returned unchanged; keep it and callback code alive through callback return.
 * Free the callback result with IdWebFreeDownstreamAuthorizationHeaderResult.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebGetAuthorizationHeaderAsync(
    const IdWebValidationResult* validationResult, const IdWebDownstreamAuthorizationHeaderInput* input, const char* downstreamApiName,
    IdWebGetAuthorizationHeaderCompletionCallbackFunc completionCallback, void* nativeContext);

/**
 * Submits header acquisition without inbound user context, copying inputs before return.
 * Application acquisition requires RequestAppToken=true; user acquisition requires an existing OBO session.
 * Normally completes exactly once on success or failure, possibly inline before this function returns.
 * @param input Required borrowed header input with acquisition options and optional explicit scopes.
 * @param downstreamApiName Optional borrowed UTF-8 entry name in DownstreamApis; NULL requires explicit scopes.
 * @param completionCallback Required completion receiving an independently owned header result.
 * @param nativeContext Host pointer returned unchanged; keep it and callback code alive through callback return.
 * Free the callback result with IdWebFreeDownstreamAuthorizationHeaderResult.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebGetAuthorizationHeaderUnauthenticatedAsync(
    const IdWebDownstreamAuthorizationHeaderInput* input, const char* downstreamApiName,
    IdWebGetAuthorizationHeaderCompletionCallbackFunc completionCallback, void* nativeContext);

/**
 * Submits an authenticated HTTPS call with optional user context, copying UTF-8 strings before return.
 * Flow follows named RequestAppToken, defaulting to false (user acquisition).
 * Acquisition and HTTP timeouts follow managed SDK/client behavior, without an additional native deadline.
 * HTTPS redirects follow HTTP-client defaults and clear Authorization.
 * Normally completes exactly once on success or failure, possibly inline before this function returns.
 * @param validationResult Optional host-authenticated exchange context; this API only parses its assertion.
 * @param input Required borrowed HTTP input with optional same-origin path/body overrides.
 * @param downstreamApiName Required borrowed UTF-8 DownstreamApis entry name selecting scopes and an HTTPS BaseUrl.
 * @param completionCallback Required completion receiving an independently owned HTTP result.
 * @param nativeContext Host pointer returned unchanged; keep it and callback code alive through callback return.
 * Free the callback result with IdWebFreeDownstreamApiResult.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebCallDownstreamApiAsync(
    const IdWebValidationResult* validationResult, const IdWebDownstreamApiInput* input, const char* downstreamApiName,
    IdWebDownstreamApiCompletionCallbackFunc completionCallback, void* nativeContext);

/**
 * Submits an HTTPS call without user context, copying UTF-8 strings before return.
 * Application acquisition requires RequestAppToken=true; user acquisition requires an existing OBO session.
 * Services without scopes are anonymous and do not acquire a token.
 * HTTPS redirects and timeouts follow managed HTTP-client defaults; redirects clear Authorization.
 * Normally completes exactly once on success or failure, possibly inline.
 * @param input Required borrowed HTTP input with optional same-origin path/body overrides.
 * @param downstreamApiName Required borrowed UTF-8 DownstreamApis entry name selecting scopes and an HTTPS BaseUrl.
 * @param completionCallback Required completion receiving an independently owned HTTP result.
 * @param nativeContext Host pointer returned unchanged; keep it and callback code alive through callback return.
 * Free the callback result with IdWebFreeDownstreamApiResult.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebCallDownstreamApiUnauthenticatedAsync(
    const IdWebDownstreamApiInput* input, const char* downstreamApiName,
    IdWebDownstreamApiCompletionCallbackFunc completionCallback, void* nativeContext);

/**
 * Frees a complete header result and all its embedded data without wiping its contents.
 * @param result Owned header result from this library, or NULL; never pass its embedded strings.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebFreeDownstreamAuthorizationHeaderResult(const IdWebDownstreamAuthorizationHeaderResult* result);

/**
 * Frees a complete HTTP result, including body and strings, without wiping its contents.
 * @param result Owned HTTP result from this library, or NULL; never free its embedded fields separately.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebFreeDownstreamApiResult(const IdWebDownstreamApiResult* result);

/**
 * Registers one process-wide logging callback for facade outcomes and managed SDK diagnostics.
 * NULL or duplicate registrations and calls from a logging callback fail without replacing the registration.
 * SDK messages follow standard Logging:LogLevel category filters (default: Information) and include category/event IDs.
 * Classified values pass through .NET redaction before delivery and are replaced with [Redacted].
 * SDK PII settings still apply. Unclassified or preformatted text may contain sensitive identifiers,
 * URLs and provider diagnostics; protect diagnostic output accordingly.
 * @param callback Required callback receiving owned messages; delivery may be concurrent.
 * @param nativeContext Host pointer kept unchanged; retain it/code until successful unassignment drains delivery.
 * @return Owned control result; free with IdWebFreeControlResult.
 */
IDWEB_API const IdWebControlResult* IDWEB_CALLTYPE IdWebAssignLogMessageCallback(IdWebLogMessageCallbackFunc callback, void* nativeContext);

/**
 * Closes log delivery and synchronously drains active logging callbacks before unregistering.
 * Idempotent when unassigned; calls from a logging callback fail.
 * If a drain is interrupted, delivery stays closed; reassignment is allowed once active callbacks finish.
 * Only successful drain permits retiring callback code/context. Owned messages may outlive unassignment.
 * @return Owned control result; free with IdWebFreeControlResult.
 */
IDWEB_API const IdWebControlResult* IDWEB_CALLTYPE IdWebUnassignLogMessageCallback();

/**
 * Frees one callback-owned log message without wiping it, not the host's nativeContext or registration.
 * @param context Complete owned message from this library, or NULL; callable after unassignment.
 */
IDWEB_API void IDWEB_CALLTYPE IdWebFreeLogMessageCallbackContext(const IdWebLogMessageCallbackContext* context);

#ifdef __cplusplus
}

#include <memory>
#ifdef _WIN32
#include <objbase.h>
#else
#include <cstdlib>
#endif // _WIN32

/** C++ ownership utilities for complete SDK result allocations. */
namespace IdWeb
{
/** Releases a complete result using the platform allocator without wiping its contents. */
template <typename T>
struct CoTaskMemDeleter
{
    /** Frees the allocation base with CoTaskMemFree on Windows or free on Linux; accepts NULL. */
    void operator()(T* ptr) const
    {
        if (ptr)
        {
#ifdef _WIN32
            ::CoTaskMemFree((void*)ptr);
#else
            free((void*)ptr);
#endif // _WIN32
        }
    }
};

/**
 * Const, noncopyable and nonmovable owner of a read-only complete result; direct deallocation does not wipe secrets.
 * Construct from a returned result pointer; never own embedded strings or bodies independently.
 */
template <typename T>
using ResultPtr = const std::unique_ptr<const T, CoTaskMemDeleter<const T>>;

}
#endif // __cplusplus
#endif // MICROSOFT_IDENTITY_WEB
