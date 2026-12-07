# Token Binding with mTLS Proof-of-Possession (mTLS PoP)

## Overview

> Note that not all clients are allowed to obtain mTLS PoP certificate as this feature is currently in private preview.

Certificate token binding (also known as mTLS PoP - Mutual TLS Proof-of-Possession) is an advanced security feature that cryptographically binds access tokens to a specific X.509 certificate. It is described in [RFC 8705](https://datatracker.ietf.org/doc/html/rfc8705). The binding ensures that even if a token is intercepted, it cannot be used by an attacker without possession of the corresponding private key.

### How It Works

1. **Token Acquisition**: When requesting an access token with token binding enabled, Microsoft Identity Web includes the certificate's thumbprint in the token request
2. **Token Binding**: The authorization server embeds a `cnf` (confirmation) claim in the issued token containing the certificate's SHA-256 thumbprint (`x5t#S256`)
3. **API Call**: The client presents both the bound token and the certificate when calling the downstream API
4. **Verification**: The API validates that the certificate presented matches the certificate reference in the token's `cnf` claim

```mermaid
sequenceDiagram
    participant Client
    participant Azure AD
    participant API

    Client->>Azure AD: Token request with certificate thumbprint
    Azure AD->>Client: Token with cnf claim (bound to certificate)
    Client->>API: MTLS_POP token + Client certificate
    API->>API: Validate token and certificate binding
    API->>Client: Protected resource
```

### Security Benefits

- **Token Theft Protection**: Stolen tokens are useless without the corresponding certificate
- **Replay Attack Prevention**: Tokens cannot be replayed from different clients
- **Enhanced Authentication**: Combines "something you have" (certificate) with traditional OAuth2 flows
- **Zero Trust Architecture**: Aligns with zero trust principles by binding credentials to specific devices

## Configuration

### Client Application Configuration

#### 1. Configure Azure AD Settings

In your `appsettings.json`, configure your Azure AD settings including the certificate:

```json
{
  "AzureAd": {
    "Instance": "https://login.microsoftonline.com/",
    "TenantId": "your-tenant-id",
    "ClientId": "your-client-id",
    "ClientCredentials": [
      {
        "SourceType": "StoreWithDistinguishedName",
        "CertificateStorePath": "CurrentUser/My",
        "CertificateDistinguishedName": "CN=YourCertificate"
      }
    ],
    "SendX5c": true
  }
}
```

#### 2. Configure Downstream API with Token Binding

Configure your downstream API section with the `MTLS_POP` protocol scheme:

```json
{
  "DownstreamApi": {
    "BaseUrl": "https://api.contoso.com/",
    "RelativePath": "api/data",
    "ProtocolScheme": "MTLS_POP",
    "RequestAppToken": true,
    "Scopes": [ "api://your-api-scope/.default" ]
  }
}
```

**Important Configuration Properties:**
- `ProtocolScheme`: Must be set to `"MTLS_POP"` to enable token binding
- `RequestAppToken`: Must be `true` (token binding currently supports only application tokens)
- `Scopes`: API scopes required for the downstream API call

#### 3. Register Services

```csharp
using Microsoft.Identity.Web;

var builder = WebApplication.CreateBuilder(args);

// Option 1: Using TokenAcquirerFactory (for console apps, background services)
var tokenAcquirerFactory = TokenAcquirerFactory.GetDefaultInstance();

tokenAcquirerFactory.Services.AddDownstreamApi(
    "DownstreamApi",
    tokenAcquirerFactory.Configuration.GetSection("DownstreamApi"));

var serviceProvider = tokenAcquirerFactory.Build();

// Option 2: Using ASP.NET Core DI (for web apps, web APIs)
builder.Services.AddAuthentication()
    .AddMicrosoftIdentityWebApp(builder.Configuration.GetSection("AzureAd"));

builder.Services.AddDownstreamApi(
    "DownstreamApi",
    builder.Configuration.GetSection("DownstreamApi"));
```

### Custom protocols and certificate-aware HTTP clients

`IDownstreamApi` and `MicrosoftIdentityMessageHandler` use
`IAuthorizationHeaderProvider2` when available. A provider can return an
`AuthorizationHeaderInformation` containing both its authorization header and
`BindingCertificate`; custom protocols do not need to use the `MTLS_POP` name.
An explicit rich-provider override takes precedence. Existing
`BaseAuthorizationHeaderProvider` subclasses that override only
`CreateAuthorizationHeaderAsync` keep that override for non-`MTLS_POP` requests;
override `CreateAuthorizationHeaderInformationAsync` to return a binding
certificate for a custom protocol.

For request-bound proofs, obtain the finalized request through
`options.AcquireTokenOptions.GetHttpRequestMessage()` and use its `Method`,
`RequestUri`, headers, and content as the authoritative signing input.
The request context is isolated for each acquisition, including retries.
Do not reconstruct an exact signing URI from `BaseUrl`, `RelativePath`, or
`GetApiUrl()`: the existing scalar helper normalizes leading slashes and cannot
represent every exact URI. For example, `//resource` and `/resource` can identify
different resources; the attached request preserves that distinction even when
the scalar helper does not.

For automatic certificate selection, the `IMsalHttpClientFactory` supplied to
`IDownstreamApi` must also implement `IMsalMtlsHttpClientFactory`.
`MicrosoftIdentityMessageHandler` accepts an `IMsalMtlsHttpClientFactory` directly
and uses a default mTLS-only factory when one is not supplied. On each acquisition,
including a claims-challenge retry, the library calls `GetHttpClient(certificate)`
with the certificate returned alongside that attempt's header. A custom factory
must configure its returned transport with that exact certificate and use
certificate-specific clients so rotation does not retain the previous certificate.

For compatibility with existing native mTLS behavior, `IDownstreamApi` falls back
to its ordinary named or unnamed `IHttpClientFactory` client if the supplied MSAL
factory does not implement `IMsalMtlsHttpClientFactory`. **This fallback does not
install or verify the returned binding certificate.** The application must
configure the matching certificate and handle rotation itself. Use the
certificate-aware factory path when the library should select transport from
the provider's certificate.

Certificate-aware clients do not automatically inherit named-client settings.
Configure proxies, timeouts, default headers, and resilience handlers on the
clients returned by the certificate-aware factory. A certificate-bound
`MicrosoftIdentityMessageHandler` send also bypasses its `InnerHandler` pipeline:
put required handlers in the factory's returned client, or before the identity
handler in the outer pipeline.

The default certificate-aware factory limits buffered responses to **1 MiB**,
as it does for native mTLS. `IDownstreamApi` buffers responses; for larger
responses, supply a certificate-aware factory whose clients set an explicitly
larger `MaxResponseContentBufferSize`. The message handler sends internally with
`ResponseHeadersRead`, so its outer `HttpClient` caller controls response buffering
and can request streaming with `HttpCompletionOption.ResponseHeadersRead`.
On modern .NET targets, cancellation is propagated to request-body buffering when
cloning a bound request or retry. Older targets lack the cancellable buffering API;
cancellation is checked before and after buffering rather than abandoning an
in-progress serialization.

### API Server Configuration

The downstream API must validate both the token and the certificate binding. Here's a complete example:

#### 1. Register Authentication Handlers

```csharp
using Microsoft.Identity.Web;

var builder = WebApplication.CreateBuilder(args);

// Add standard JWT Bearer authentication
builder.Services.AddMicrosoftIdentityWebApiAuthentication(builder.Configuration);

// Add custom MTLS_POP authentication handler
builder.Services.AddAuthentication()
    .AddScheme<AuthenticationSchemeOptions, MtlsPopAuthenticationHandler>(
        "MTLS_POP",
        options => { });

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.Run();
```

#### 2. Implement mTLS PoP Authentication Handler

```csharp
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

public class MtlsPopAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string ProtocolScheme = "MTLS_POP";

    public MtlsPopAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // 1. Extract the MTLS_POP authorization header
        var authHeader = Request.Headers.Authorization.FirstOrDefault();
        if (string.IsNullOrEmpty(authHeader) ||
            !authHeader.StartsWith($"{ProtocolScheme} ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var authToken = authHeader.Substring($"{ProtocolScheme} ".Length).Trim();

        try
        {
            // 2. Parse the JWT token
            var handler = new JsonWebTokenHandler();
            var token = handler.ReadJsonWebToken(authToken);

            // 3. Extract the 'cnf' claim
            var cnfClaim = token.Claims.FirstOrDefault(c => c.Type == "cnf");
            if (cnfClaim == null)
            {
                return AuthenticateResult.Fail("Missing 'cnf' claim in MTLS_POP token");
            }

            // 4. Extract certificate thumbprint from cnf claim
            var cnfJson = JsonDocument.Parse(cnfClaim.Value);
            if (!cnfJson.RootElement.TryGetProperty("x5t#S256", out var x5tS256Element))
            {
                return AuthenticateResult.Fail("Missing 'x5t#S256' in cnf claim");
            }

            var expectedThumbprint = x5tS256Element.GetString();

            // 5. Get client certificate from TLS connection
            var clientCert = Context.Connection.ClientCertificate;
            if (clientCert != null)
            {
                var actualThumbprint = GetCertificateThumbprint(clientCert);

                // 6. Validate certificate binding
                if (!string.Equals(actualThumbprint, expectedThumbprint,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return AuthenticateResult.Fail(
                        "Certificate thumbprint mismatch with cnf claim");
                }
            }

            // 7. Create claims principal
            var claims = token.Claims.Select(c => new Claim(c.Type, c.Value)).ToList();
            var identity = new ClaimsIdentity(claims, ProtocolScheme);
            var principal = new ClaimsPrincipal(identity);
            var ticket = new AuthenticationTicket(principal, ProtocolScheme);

            return AuthenticateResult.Success(ticket);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error validating mTLS PoP token");
            return AuthenticateResult.Fail($"Validation error: {ex.Message}");
        }
    }

    private static string GetCertificateThumbprint(X509Certificate2 certificate)
    {
        using var sha256 = SHA256.Create();
        var hash = sha256.ComputeHash(certificate.RawData);
        return Base64UrlEncoder.Encode(hash);
    }
}
```

## Usage Examples

### Console Application / Daemon Service

```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web;

public class Program
{
    public static async Task Main(string[] args)
    {
        // Create and configure token acquirer
        var tokenAcquirerFactory = TokenAcquirerFactory.GetDefaultInstance();

        tokenAcquirerFactory.Services.AddDownstreamApi(
            "SecureApi",
            tokenAcquirerFactory.Configuration.GetSection("DownstreamApis:SecureApi"));

        var serviceProvider = tokenAcquirerFactory.Build();

        // Get IDownstreamApi instance
        var downstreamApi = serviceProvider.GetRequiredService<IDownstreamApi>();

        // Call API with mTLS PoP token
        var response = await downstreamApi.GetForAppAsync<ApiResponse>("SecureApi");

        Console.WriteLine($"Result: {response?.Data}");
    }
}

public class ApiResponse
{
    public string? Data { get; set; }
}
```

### ASP.NET Core Web Application

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.Identity.Abstractions;

[ApiController]
[Route("api/[controller]")]
public class DataController : ControllerBase
{
    private readonly IDownstreamApi _downstreamApi;
    private readonly ILogger<DataController> _logger;

    public DataController(
        IDownstreamApi downstreamApi,
        ILogger<DataController> logger)
    {
        _downstreamApi = downstreamApi;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> GetSecureData()
    {
        try
        {
            // Call downstream API with mTLS PoP token binding
            var data = await _downstreamApi.GetForAppAsync<SecureData>(
                "SecureApi");

            return Ok(data);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve secure data");
            return StatusCode(500, "Failed to retrieve data");
        }
    }
}

public class SecureData
{
    public string? Id { get; set; }
    public string? Value { get; set; }
}
```

### Using DownstreamApiOptions Programmatically

```csharp
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web;

public class SecureApiService
{
    private readonly IDownstreamApi _downstreamApi;

    public SecureApiService(IDownstreamApi downstreamApi)
    {
        _downstreamApi = downstreamApi;
    }

    public async Task<T?> CallSecureApiAsync<T>(string endpoint) where T : class
    {
        return await _downstreamApi.GetForAppAsync<T>(
            serviceName: null,
            downstreamApiOptionsOverride: options =>
            {
                options.BaseUrl = "https://api.secure.com";
                options.RelativePath = endpoint;
                options.ProtocolScheme = "MTLS_POP";
                options.RequestAppToken = true;
                options.Scopes = new[] { "api://secure-api/.default" };
            });
    }
}
```

### Using MicrosoftIdentityMessageHandler with Token Binding

`MicrosoftIdentityMessageHandler` supports mTLS PoP token binding through the `AddMicrosoftIdentityMessageHandler` extension methods. When `ProtocolScheme` is set to `"MTLS_POP"`, the handler automatically acquires a bound token and sends requests through an mTLS-configured HTTP client.

#### Inline Configuration

```csharp
// Program.cs
services.AddHttpClient("MtlsPopClient", client =>
{
    client.BaseAddress = new Uri("https://api.contoso.com");
})
.AddMicrosoftIdentityMessageHandler(options =>
{
    options.Scopes.Add("api://contoso/.default");
    options.ProtocolScheme = "MTLS_POP";
    options.RequestAppToken = true;
});

// Usage in a service
public class SecureApiService
{
    private readonly HttpClient _httpClient;

    public SecureApiService(IHttpClientFactory factory)
    {
        _httpClient = factory.CreateClient("MtlsPopClient");
    }

    public async Task<string> GetSecureDataAsync()
    {
        // Authentication and mTLS certificate binding are automatic
        var response = await _httpClient.GetAsync("/api/secure-data");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }
}
```

#### Configuration from appsettings.json

**appsettings.json:**
```json
{
  "DownstreamApis": {
    "SecureApi": {
      "Scopes": ["api://secure-api/.default"],
      "ProtocolScheme": "MTLS_POP",
      "RequestAppToken": true
    }
  }
}
```

**Program.cs:**
```csharp
services.AddHttpClient("SecureApiClient", client =>
{
    client.BaseAddress = new Uri("https://secure-api.example.com");
})
.AddMicrosoftIdentityMessageHandler(
    configuration.GetSection("DownstreamApis:SecureApi"));
```

#### Per-Request Token Binding

Use per-request options when some requests need token binding and others do not:

```csharp
services.AddHttpClient("FlexibleClient")
    .AddMicrosoftIdentityMessageHandler();

// In a service:
public async Task<string> CallWithTokenBindingAsync()
{
    var request = new HttpRequestMessage(HttpMethod.Get, "https://api.contoso.com/secure")
        .WithAuthenticationOptions(options =>
        {
            options.Scopes.Add("api://contoso/.default");
            options.ProtocolScheme = "MTLS_POP";
            options.RequestAppToken = true;
        });

    var response = await _httpClient.SendAsync(request);
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadAsStringAsync();
}
```

For more information about `MicrosoftIdentityMessageHandler`, see [Custom APIs Documentation](custom-apis.md#microsoftidentitymessagehandler---for-httpclient-integration).

### Custom HttpClient with Authorization Header Provider

For scenarios requiring more control over HTTP requests:

```csharp
using Microsoft.Identity.Abstractions;
using System.Net.Http.Headers;

public class CustomApiClient
{
    private readonly IAuthorizationHeaderProvider _authProvider;
    private readonly IHttpClientFactory _httpClientFactory;

    public CustomApiClient(
        IAuthorizationHeaderProvider authProvider,
        IHttpClientFactory httpClientFactory)
    {
        _authProvider = authProvider;
        _httpClientFactory = httpClientFactory;
    }

    public async Task<string> CallApiWithCustomLogicAsync()
    {
        // Create downstream API options for mTLS PoP
        var apiOptions = new DownstreamApiOptions
        {
            BaseUrl = "https://api.contoso.com",
            ProtocolScheme = "MTLS_POP",
            RequestAppToken = true,
            Scopes = new[] { "api://contoso/.default" }
        };

        // Get authorization header with binding certificate info
        var authResult = await (_authProvider as IBoundAuthorizationHeaderProvider)
            ?.CreateBoundAuthorizationHeaderAsync(apiOptions)!;

        if (authResult.IsSuccess)
        {
            // Create HTTP client with certificate binding
            var httpClient = authResult.Value.BindingCertificate != null
                ? CreateMtlsHttpClient(authResult.Value.BindingCertificate)
                : _httpClientFactory.CreateClient();

            // Set authorization header
            httpClient.DefaultRequestHeaders.Authorization =
                AuthenticationHeaderValue.Parse(authResult.Value.AuthorizationHeaderValue);

            // Make API call
            var response = await httpClient.GetAsync(
                $"{apiOptions.BaseUrl}/api/endpoint");

            return await response.Content.ReadAsStringAsync();
        }

        throw new InvalidOperationException("Failed to acquire token");
    }

    private HttpClient CreateMtlsHttpClient(X509Certificate2 certificate)
    {
        var handler = new HttpClientHandler();
        handler.ClientCertificates.Add(certificate);
        return new HttpClient(handler);
    }
}
```

## Federated Identity Credentials (FIC) with token binding

Token binding also composes with **Federated Identity Credentials**, where the
confidential client authenticates with a signed assertion instead of (or in
addition to) a local certificate. In these flows the **binding certificate is
returned by the inner token acquisition that produced the assertion** — it flows
automatically with the assertion, so you never configure a second
binding-certificate credential.

Two binding-capable assertion sources are supported:

- `SignedAssertionFromManagedIdentity` (FIC with Managed Identity)
- `CustomSignedAssertion` from the OIDC IdP provider
  (`Microsoft.Identity.Web.OidcFIC`, `AddOidcFic()`)

Managed identity mTLS PoP uses `WithMtlsProofOfPossession()` without key
attestation by default. To also apply `WithAttestationSupport()` on supported
hosts, install the optional `Microsoft.Identity.Web.KeyAttestation` package and
register it:

```csharp
builder.Services.AddMicrosoftIdentityWebKeyAttestation();
```

For applications using `TokenAcquirerFactory`, register it before building the
service provider:

```csharp
var tokenAcquirerFactory = TokenAcquirerFactory.GetDefaultInstance();
tokenAcquirerFactory.Services.AddMicrosoftIdentityWebKeyAttestation();

var serviceProvider = tokenAcquirerFactory.Build();
```

The resulting behavior is:

- Default: `WithMtlsProofOfPossession()`
- Optional package and registration:
  `WithMtlsProofOfPossession()` + `WithAttestationSupport()`

Only applications that reference this package receive the native key-attestation
runtime assets.

### OIDC FIC producing a final `mtls_pop` token

The caller requests `ProtocolScheme = "MTLS_POP"`. The inner OIDC exchange is
performed in token-binding mode, and the final access token is `mtls_pop`, bound
to the certificate returned by the inner acquisition.

```json
{
  "AzureAd": {
    "Instance": "https://login.microsoftonline.com/",
    "TenantId": "<outer-tenant>",
    "ClientId": "<outer-client-id>",
    "ClientCapabilities": [ "cp1" ],
    "ClientCredentials": [
      {
        "SourceType": "CustomSignedAssertion",
        "CustomSignedAssertionProviderName": "OidcIdpSignedAssertion",
        "CustomSignedAssertionProviderData": { "ConfigurationSection": "OidcFicIdp" }
      }
    ]
  },
  "OidcFicIdp": {
    "Instance": "https://login.microsoftonline.com/",
    "TenantId": "<inner-tenant>",
    "ClientId": "<inner-client-id>",
    "ClientCredentials": [
      {
        "SourceType": "StoreWithDistinguishedName",
        "CertificateStorePath": "CurrentUser/My",
        "CertificateDistinguishedName": "CN=MyInnerAppCert"
      }
    ]
  }
}
```

Register the provider with `services.AddOidcFic();` and request the token with
`ProtocolScheme = "MTLS_POP"` (as shown in the usage examples above). The
returned `AuthorizationHeaderInformation.BindingCertificate` is non-null and the
token's `cnf.x5t#S256` equals the base64url SHA-256 thumbprint of that
certificate.

### OIDC FIC using a bound client assertion while producing a final `Bearer` token

Set `UseBoundCredential = true` on the **outer** OIDC `CustomSignedAssertion`
credential and do **not** request `MTLS_POP`. The client assertion is sent as
`jwt-pop` over mTLS (authentication is sender-constrained), while the resulting
access token remains a regular `Bearer` — downstream APIs are unaffected.

```json
{
  "ClientCredentials": [
    {
      "SourceType": "CustomSignedAssertion",
      "CustomSignedAssertionProviderName": "OidcIdpSignedAssertion",
      "CustomSignedAssertionProviderData": { "ConfigurationSection": "OidcFicIdp" },
      "UseBoundCredential": true
    }
  ]
}
```

### OIDC FIC where the inner application uses Managed Identity

The inner (`OidcFicIdp`) application can itself use
`SignedAssertionFromManagedIdentity`. Managed Identity mints the assertion and a
binding certificate; that same certificate flows through the OIDC leg and on to
the outer application, producing the common three-leg flow:

```text
Managed Identity      -> assertion + binding certificate
Inner Entra/OIDC app  -> OIDC FIC assertion + same binding certificate
Outer Entra app       -> final Bearer or mtls_pop token
```

**Key points**

- The binding certificate is returned by the inner token acquisition and flows
  automatically with the assertion.
- No duplicate binding-certificate credential is configured.
- `UseBoundCredential` belongs on the **outer** OIDC `CustomSignedAssertion`
  credential for the final-`Bearer` scenario.
- `ProtocolScheme = "MTLS_POP"` selects the final-`mtls_pop` scenario.

## Token Structure

### Standard OAuth2 Token
```json
{
  "aud": "api://your-api",
  "iss": "https://login.microsoftonline.com/tenant-id/",
  "iat": 1234567890,
  "exp": 1234571490,
  "appid": "client-id",
  "tid": "tenant-id"
}
```

### mTLS PoP Token with Binding
```json
{
  "aud": "api://your-api",
  "iss": "https://login.microsoftonline.com/tenant-id/",
  "iat": 1234567890,
  "exp": 1234571490,
  "appid": "client-id",
  "tid": "tenant-id",
  "cnf": {
    "x5t#S256": "buc7x2HxS_hPnVJb9J5mwPr6jCw8Y_2LHDz-gp_-6KM"
  }
}
```

The `cnf` (confirmation) claim contains the SHA-256 thumbprint of the certificate, Base64Url-encoded.

## Current Limitations

### Application Tokens Only
Token binding currently supports **only application (app-only) tokens**. Delegated (user) tokens are not supported.

### Protocol Scheme Requirement
The `ProtocolScheme` property must be explicitly set to `"MTLS_POP"` to enable token binding. If not set, standard Bearer authentication is used.

### Certificate Requirements
- The certificate must be configured in `ClientCredentials` with `SendX5c` set to `true`
- The certificate must be accessible at token acquisition time

## Troubleshooting

### Common Issues

#### 1. "Missing 'cnf' claim in token"

**Cause**: Token binding was not properly configured or the token is a standard Bearer token.

**Solution**:
```json
{
  "DownstreamApi": {
    "ProtocolScheme": "MTLS_POP",  // ensure this is set
    "RequestAppToken": true
  }
}
```

#### 2. "Certificate thumbprint mismatch"

**Cause**: The certificate presented to the API doesn't match the one used for token acquisition.

**Solution**:
- Verify the same certificate is used for both token acquisition and API calls
- Check certificate loading configuration in `ClientCredentials`
- Ensure certificate is not expired or renewed

#### 3. "A certificate, which is required for token binding, is missing"

**Cause**: No certificate is configured in Azure AD settings.

**Solution**:
```json
{
  "AzureAd": {
    "ClientCredentials": [
      {
        "SourceType": "StoreWithDistinguishedName",
        "CertificateStorePath": "CurrentUser/My",
        "CertificateDistinguishedName": "CN=YourCertificate"
      }
    ],
    "SendX5c": true  // required for token binding
  }
}
```

#### 4. "Token binding requires enabled app token acquisition"

**Cause**: `RequestAppToken` is not set to `true`.

**Solution**:
```csharp
var options = new DownstreamApiOptions
{
    ProtocolScheme = "MTLS_POP",
    RequestAppToken = true,  // must be true
};
```

### Debugging Tips

#### Enable Detailed Logging

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.Identity.Web": "Debug"
    }
  }
}
```

#### Inspect Token Claims

```csharp
var handler = new JsonWebTokenHandler();
var token = handler.ReadJsonWebToken(tokenString);

foreach (var claim in token.Claims)
{
    Console.WriteLine($"{claim.Type}: {claim.Value}");
}

// Look for 'cnf' claim with x5t#S256
var cnfClaim = token.Claims.FirstOrDefault(c => c.Type == "cnf");
```

#### Verify Certificate Thumbprint

```csharp
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.IdentityModel.Tokens;

var cert = new X509Certificate2("path/to/cert.pfx", "password");
using var sha256 = SHA256.Create();
var hash = sha256.ComputeHash(cert.RawData);
var thumbprint = Base64UrlEncoder.Encode(hash);
Console.WriteLine($"Certificate thumbprint: {thumbprint}");
```

## Security Considerations

### Certificate Management
- **Store securely**: Use Azure Key Vault or secure certificate stores
- **Rotate regularly**: Implement certificate rotation procedures
- **Monitor expiration**: Set up alerts for certificate expiration
- **Restrict access**: Limit who can access certificate private keys

### Network Security
- **Require TLS 1.2+**: Ensure all connections use modern TLS versions
- **Validate certificates**: Implement proper certificate validation on the server
- **Use strong ciphers**: Configure secure cipher suites

### Token Handling
- **Short lifetimes**: Use short-lived tokens (recommended: 1 hour)
- **Proper storage**: Never log or expose tokens
- **Validate thoroughly**: Check all claims, expiration, and binding

## Best Practices

1. **Always use HTTPS**: mTLS PoP requires secure transport
2. **Use a certificate that stores the private key material in hardware, e.g., in TPM**: Utilize hardware over software security for a better protection
3. **Implement proper error handling**: Gracefully handle certificate and token errors
4. **Monitor certificate expiration**: Automate certificate renewal
5. **Use separate certificates per environment**: Dev, staging, and production certificates
6. **Log security events**: Track token binding failures and certificate mismatches
7. **Test certificate rotation**: Ensure your application handles certificate updates
8. **Document your configuration**: Keep clear documentation of certificate requirements

## Related Resources

- [Microsoft Identity Web Documentation](../README.md)
- [Calling Downstream APIs Overview](calling-downstream-apis-README.md)
- [Custom APIs Documentation](custom-apis.md)
- [Microsoft Entra Certificate Credentials](https://learn.microsoft.com/entra/identity-platform/certificate-credentials)
- [OAuth 2.0 Mutual-TLS Client Authentication](https://datatracker.ietf.org/doc/html/rfc8705)

## Sample Code

Complete working samples demonstrating mTLS PoP token binding are available in the repository:

- **Client Application**: [`tests/DevApps/MtlsPop/MtlsPopClient`](../../tests/DevApps/MtlsPop/MtlsPopClient)
- **Web API Server**: [`tests/DevApps/MtlsPop/MtlsPopWebApi`](../../tests/DevApps/MtlsPop/MtlsPopWebApi)

These samples demonstrate:
- Complete client and server configuration
- Token acquisition with certificate binding
- Custom authentication handler implementation
- Certificate validation and thumbprint verification
