// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeAuthorizationHeaderRequest
{
    private const int MaximumScopeCount = 256;
    private string? _downstreamApiName;
    private string[]? _scopes;
    private string? _subject;
    private string? _tenant;
    private string? _claims;
    private string? _clientId;
    private string? _certificate;
    private string? _assertion;
    private string? _region;
    private string? _clientClaims;
    private string? _session;
    private string? _fmiPath;
    private bool _refresh;

    internal Guid CorrelationId { get; private set; } = Guid.NewGuid();
    internal string? SessionKey { get; private set; }
    internal string? DownstreamApiName => _downstreamApiName;
    internal string? SignedAssertion => _assertion;

    internal static unsafe NativeAuthorizationHeaderRequest Read(NativeValidationResult* context, NativeDownstreamAuthorizationHeaderInput* input, byte* downstreamApiName, out Guid correlationId)
    {
        correlationId = Guid.NewGuid();
        if (input is null)
        {
            throw new ArgumentException("A header input is required.");
        }

        string? correlation = NativeMarshalling.ReadText(input->CorrelationId);
        if (string.IsNullOrWhiteSpace(correlation) && context is not null)
        {
            correlation = NativeMarshalling.ReadText(context->CorrelationId);
        }

        if (Guid.TryParse(correlation, out Guid parsedCorrelationId))
        {
            correlationId = parsedCorrelationId;
        }

        var request = new NativeAuthorizationHeaderRequest { CorrelationId = correlationId };
        NativeDownstreamApiOptionsOverrides overrides = input->Overrides;
        if (overrides.Scopes is not null && overrides.ScopesCount != 0)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(overrides.ScopesCount);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(overrides.ScopesCount, MaximumScopeCount);
            request._scopes = new string[overrides.ScopesCount];
            for (int i = 0; i < request._scopes.Length; i++)
            {
                request._scopes[i] = NativeMarshalling.ReadText(overrides.Scopes[i])
                    ?? throw new ArgumentException("A scope cannot be null.");
            }
        }

        request._downstreamApiName = NativeMarshalling.ReadText(downstreamApiName);
        request._subject = context is null ? null : NativeMarshalling.ReadText(context->SubjectToken);
        request._tenant = NativeMarshalling.ReadText(overrides.Tenant);
        request._claims = NativeMarshalling.ReadText(overrides.ClaimsJson);
        request._clientId = NativeMarshalling.ReadText(overrides.ManagedIdentityClientId);
        request._certificate = NativeMarshalling.ReadText(overrides.ManagedIdentityBase64encodedCertificate);
        request._assertion = NativeMarshalling.ReadText(overrides.SignedClientAssertion);
        request._region = NativeMarshalling.ReadText(overrides.AzureRegion);
        request._clientClaims = NativeMarshalling.ReadText(overrides.ClientAssertionClaims);
        request._session = NativeMarshalling.ReadText(overrides.LongRunningWebApiSessionKey);
        request._fmiPath = NativeMarshalling.ReadText(overrides.FmiPath);
        request._refresh = overrides.ForceRefresh;
        if (context is not null && context->HttpResponseStatusCode != 200)
        {
            throw new ArgumentException("The host authentication context must report success.");
        }

        if (request._claims is not null)
        {
            request._claims = WebUtility.UrlDecode(request._claims);
            ValidateJsonObject(request._claims);
        }

        if (request._clientClaims is not null)
        {
            ValidateJsonObject(request._clientClaims);
        }

        return request;
    }

    private static void ValidateJsonObject(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Claims must be a JSON object.");
        }
    }

    internal static void ValidateAssertion(string assertion, string? clientId)
    {
        var jwt = new JsonWebToken(assertion);
        if (jwt.IsEncrypted || string.IsNullOrEmpty(jwt.EncodedSignature)
            || string.IsNullOrEmpty(jwt.Alg) || string.Equals(jwt.Alg, "none", StringComparison.OrdinalIgnoreCase)
            || jwt.ValidTo <= DateTime.UtcNow || string.IsNullOrEmpty(clientId)
            || !string.Equals(jwt.Issuer, clientId, StringComparison.Ordinal)
            || !string.Equals(jwt.Subject, clientId, StringComparison.Ordinal))
        {
            throw new ArgumentException("The client assertion must be signed, unencrypted, unexpired and match the selected client ID.");
        }
    }

    internal NativeAcquisitionContext CreateAcquisitionContext(NativeEnvironment environment, bool allowAnonymous)
    {
        IConfigurationSection? section = null;
        DownstreamApiOptions downstreamApiOptions = new();
        if (_downstreamApiName is not null)
        {
            if (!environment.DownstreamApiNames.Contains(_downstreamApiName))
            {
                throw new ArgumentException("The downstream service is not configured.");
            }

            section = environment.Configuration.GetSection("DownstreamApis").GetSection(_downstreamApiName);
            downstreamApiOptions = new DownstreamApiOptions(
                environment.Services.GetRequiredService<IOptionsMonitor<DownstreamApiOptions>>().Get(_downstreamApiName));
        }

        bool isTokenBinding = string.Equals(downstreamApiOptions.ProtocolScheme, "MTLS_POP", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(downstreamApiOptions.ProtocolScheme)
            && !string.Equals(downstreamApiOptions.ProtocolScheme, "Bearer", StringComparison.OrdinalIgnoreCase)
            && !isTokenBinding)
        {
            throw new NotSupportedException("This acquisition supports Bearer and MTLS_POP tokens only.");
        }

        AcquireTokenOptions configured = downstreamApiOptions.AcquireTokenOptions;
        var managedIdentity = configured.ManagedIdentity;

        // The binder does not instantiate the empty object selecting system-assigned identity.
        if (managedIdentity is null && section?["AcquireTokenOptions:ManagedIdentity"] == "{}")
        {
            managedIdentity = new();
        }

        var options = new TokenAcquisitionOptions
        {
            AuthenticationOptionsName = configured.AuthenticationOptionsName,
            Tenant = _tenant ?? configured.Tenant,
            UserFlow = configured.UserFlow,
            Claims = _claims ?? configured.Claims,
            CorrelationId = CorrelationId,
            ForceRefresh = _refresh,
            LongRunningWebApiSessionKey = _session ?? configured.LongRunningWebApiSessionKey,
            FmiPath = _fmiPath ?? configured.FmiPath,
            ManagedIdentity = managedIdentity,
            PopPublicKey = configured.PopPublicKey,
            PopClaim = configured.PopClaim,
            ExtraParameters = configured.ExtraParameters is null ? new() : new Dictionary<string, object>(configured.ExtraParameters),
            ExtraQueryParameters = configured.ExtraQueryParameters is null ? null : new Dictionary<string, string>(configured.ExtraQueryParameters),
            ExtraHeadersParameters = configured.ExtraHeadersParameters is null ? null : new Dictionary<string, string>(configured.ExtraHeadersParameters),
        };
        string name = options.AuthenticationOptionsName ?? string.Empty;
        if (options.LongRunningWebApiSessionKey == "AllocateForMe")
        {
            options.LongRunningWebApiSessionKey = AcquireTokenOptions.LongRunningWebApiSessionKeyAuto;
        }

        if (name.Length != 0 && !environment.ApplicationNames.Contains(name))
        {
            throw new ArgumentException("The application name is not configured; names are case-sensitive.");
        }

        string[] scopes = _scopes ?? downstreamApiOptions.Scopes?.ToArray() ?? Array.Empty<string>();
        bool app = downstreamApiOptions.RequestAppToken;

        bool anonymous = allowAnonymous && scopes.Length == 0;
        if (isTokenBinding && (!app || anonymous))
        {
            throw new ArgumentException("MTLS_POP requires application token acquisition with nonempty scopes.");
        }

        if ((!anonymous && scopes.Length == 0) || scopes.Any(string.IsNullOrWhiteSpace)
            || (!anonymous && app && (scopes.Length != 1 || !scopes[0].EndsWith("/.default", StringComparison.OrdinalIgnoreCase))))
        {
            throw new ArgumentException("Supply nonempty scopes; application tokens require one resource/.default scope.");
        }

        if (!app && !anonymous && _subject is null && string.IsNullOrEmpty(options.LongRunningWebApiSessionKey))
        {
            throw new ArgumentException("A user assertion is required for OBO.");
        }

        if (options.PopPublicKey is not null || options.PopClaim is not null)
        {
            throw new NotSupportedException("Signed HTTP proof-of-possession acquisition is not enabled by this implementation.");
        }

        if (options.ManagedIdentity is not null && !isTokenBinding)
        {
            throw new NotSupportedException("Managed-identity acquisition requires MTLS_POP in this implementation.");
        }

        if (options.ManagedIdentity is not null &&
            (_clientId is not null || _certificate is not null || _assertion is not null || _clientClaims is not null))
        {
            throw new ArgumentException("Managed identity cannot use confidential-client credential overrides.");
        }

        if (isTokenBinding && _assertion is not null)
        {
            throw new ArgumentException("A supplied client assertion alone cannot provide an MTLS_POP binding certificate.");
        }

        MicrosoftIdentityApplicationOptions identity = environment.Services
            .GetRequiredService<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>().Get(name);
        if ((_clientId is not null && (_certificate is null) == (_assertion is null))
            || (_certificate is not null && _clientId is null)
            || (_region is not null && _clientId is null)
            || (_certificate is not null && _assertion is not null))
        {
            throw new ArgumentException("A client override requires exactly one certificate or signed assertion and a client ID.");
        }

        if (_clientClaims is not null)
        {
            if (_assertion is not null)
            {
                throw new ArgumentException("Client assertion claims cannot modify an already signed assertion.");
            }

            options.ExtraParameters["IDWEB_CLIENT_ASSERTION_CLAIMS"] = _clientClaims;
        }

        if (_clientId is not null || _assertion is not null)
        {
            string effectiveClientId = _clientId ?? identity.ClientId
                ?? throw new ArgumentException("A client ID is required.");
            if (string.IsNullOrWhiteSpace(effectiveClientId))
            {
                throw new ArgumentException("A nonempty client ID is required.");
            }

            CredentialDescription credential;
            if (_certificate is not null)
            {
                byte[] bytes = Convert.FromBase64String(_certificate);
                try
                {
                    using X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12(
                        bytes, null, X509KeyStorageFlags.EphemeralKeySet);
                    if (!certificate.HasPrivateKey)
                    {
                        throw new ArgumentException("The supplied certificate must have a private key.");
                    }
                }
                finally
                {
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
                }

                credential = new CredentialDescription
                {
                    SourceType = CredentialSource.Base64Encoded,
                    Base64EncodedValue = _certificate,
                };
            }
            else
            {
                ValidateAssertion(_assertion!, effectiveClientId);
                credential = new CredentialDescription
                {
                    SourceType = CredentialSource.CustomSignedAssertion,
                    CustomSignedAssertionProviderName = "NativePerRequestClientAssertion",
                };
            }

            // Use the managed request-local identity channel, not shared named-options mutation.
            options.ExtraParameters["IDWEB_FMI_MICROSOFT_IDENTITY_OPTIONS"] = new MicrosoftIdentityApplicationOptions
            {
                Instance = identity.Instance,
                Authority = identity.Authority,
                TenantId = options.Tenant ?? identity.TenantId,
                ClientId = effectiveClientId,
                AzureRegion = _region ?? identity.AzureRegion,
                SendX5C = identity.SendX5C,
                ClientCredentials = new[] { credential },
            };
        }

        ClaimsPrincipal? user = null;
        if (!app && !anonymous && _subject is not null)
        {
            var jwt = new JsonWebToken(_subject);
            if (jwt.IsEncrypted)
            {
                throw new ArgumentException("The user assertion must be an unencrypted JWT.");
            }

            var userIdentity = new CaseSensitiveClaimsIdentity(jwt.Claims, "NativeHost");
            userIdentity.BootstrapContext = _subject;
            user = new ClaimsPrincipal(userIdentity);
        }

        downstreamApiOptions.Scopes = scopes;
        downstreamApiOptions.AcquireTokenOptions = options;
        return new NativeAcquisitionContext(downstreamApiOptions, options, user);
    }

    internal async Task<OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>> AcquireAsync(NativeEnvironment environment)
    {
        var acquisitionContext = CreateAcquisitionContext(environment, allowAnonymous: false);
        TokenAcquisitionOptions options = acquisitionContext.TokenOptions;
        using var serviceScope = environment.Services.CreateScope();
        IAuthorizationHeaderProvider2 acquisition = serviceScope.ServiceProvider.GetRequiredService<IAuthorizationHeaderProvider2>();
        string? previous = NativeClientAssertionProvider.Assertion.Value;
        NativeClientAssertionProvider.Assertion.Value = _assertion;
        try
        {
            var result = await acquisition.CreateAuthorizationHeaderInformationAsync(
                acquisitionContext.DownstreamOptions.Scopes!,
                acquisitionContext.DownstreamOptions,
                acquisitionContext.User,
                options.CancellationToken).ConfigureAwait(false);
            if (result.Succeeded
                && string.Equals(acquisitionContext.DownstreamOptions.ProtocolScheme, "MTLS_POP", StringComparison.OrdinalIgnoreCase)
                && result.Result?.BindingCertificate?.HasPrivateKey != true)
            {
                throw new InvalidOperationException("The SDK did not return a private-key binding certificate for MTLS_POP.");
            }

            SessionKey = options.LongRunningWebApiSessionKey;
            return result;
        }
        finally
        {
            NativeClientAssertionProvider.Assertion.Value = previous;
        }
    }
}
