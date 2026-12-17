// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public sealed class NativeHeaderAcquisitionTests
{
    private const string ClientId = "11111111-1111-1111-1111-111111111111";
    private const string Tenant = "22222222-2222-2222-2222-222222222222";
    private const string OverrideTenant = "44444444-4444-4444-4444-444444444444";
    private const string AlternateClientId = "33333333-3333-3333-3333-333333333333";

    [Fact]
    public async Task CertificateAppAcquisitionForwardsTenantScopesX5cAndClientClaimsAsync()
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        NativeAuthorizationHeaderRequest request = CreateRequest("api://changed/.default", tenant: OverrideTenant,
            clientClaims: """{"native_test":"custom-value"}""");

        // Act
        var result = await request.AcquireAsync(environment);

        // Assert
        Dictionary<string, string> body = Assert.Single(server.Bodies);
        Assert.True(result.Succeeded);
        Assert.Equal("Bearer access-token", result.Result!.AuthorizationHeaderValue);
        Assert.Equal("client_credentials", body["grant_type"]);
        Assert.Contains("api://changed/.default", body["scope"], StringComparison.Ordinal);
        Assert.Contains(OverrideTenant, Assert.Single(server.TokenUrls), StringComparison.Ordinal);
        var assertion = new JsonWebToken(body["client_assertion"]);
        Assert.False(string.IsNullOrEmpty(assertion.GetHeaderValue<string>("x5c")));
        Assert.Equal("custom-value", assertion.GetClaim("native_test").Value);
    }

    [Fact]
    public async Task OboUsesHostUserAssertionAndDistinctCertificateClientAssertionAsync()
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        string subject = CreateJwt("host-user");
        NativeAuthorizationHeaderRequest request = CreateRequest("api://resource/read", subject: subject, tenant: Tenant, service: "Obo");

        // Act
        await request.AcquireAsync(environment);

        // Assert
        Dictionary<string, string> body = Assert.Single(server.Bodies);
        Assert.Equal("urn:ietf:params:oauth:grant-type:jwt-bearer", body["grant_type"]);
        Assert.Equal("on_behalf_of", body["requested_token_use"]);
        Assert.Equal(subject, body["assertion"]);
        Assert.NotEqual(subject, body["client_assertion"]);
        Assert.Equal(ClientId, new JsonWebToken(body["client_assertion"]).Issuer);
    }

    [Fact]
    public async Task RuntimeCertificateRotationDoesNotReplaceConfiguredCredentialAsync()
    {
        // Arrange
        string configured = CreateCertificate();
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(configured, server);

        // Act
        await CreateRequest("api://resource/.default").AcquireAsync(environment);
        await CreateRequest("api://resource/.default", certificate: CreateCertificate(), clientId: ClientId).AcquireAsync(environment);
        await CreateRequest("api://resource/.default").AcquireAsync(environment);

        // Assert
        Assert.Equal(3, server.Bodies.Count);
        string[] thumbprints = server.Bodies.Select(body =>
            new JsonWebToken(body["client_assertion"]).GetHeaderValue<string>("x5t#S256")).ToArray();
        Assert.NotEqual(thumbprints[0], thumbprints[1]);
        Assert.Equal(thumbprints[0], thumbprints[2]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuppliedAssertionsAreRequestLocalForAppAndOboAsync(bool obo)
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        string first = CreateJwt(ClientId);
        string second = CreateJwt(ClientId);
        string? subject = obo ? CreateJwt("host-user") : null;
        string scope = obo ? "api://resource/read" : "api://resource/.default";

        // Act
        await Task.WhenAll(
            CreateRequest(scope, subject: subject, assertion: first, service: obo ? "Obo" : "Exact").AcquireAsync(environment),
            CreateRequest(scope, subject: subject, assertion: second, service: obo ? "Obo" : "Exact").AcquireAsync(environment));

        // Assert
        Assert.Equal(2, server.Bodies.Count);
        Assert.Contains(server.Bodies, body => body["client_assertion"] == first);
        Assert.Contains(server.Bodies, body => body["client_assertion"] == second);
    }

    [Fact]
    public async Task NamedApplicationSelectionIsExactAndDoesNotFallBackAsync()
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);

        // Act and assert
        await CreateRequest("api://resource/.default", service: "Exact").AcquireAsync(environment);
        await CreateRequest("api://resource/.default", service: "Alternate").AcquireAsync(environment);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateRequest("api://resource/.default", service: "WrongCase").AcquireAsync(environment));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateRequest("api://resource/.default", service: "exact").AcquireAsync(environment));
        Assert.Equal(2, server.Bodies.Count);
        Assert.Equal(ClientId, server.Bodies[0]["client_id"]);
        Assert.Equal(AlternateClientId, server.Bodies[1]["client_id"]);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RequestAppTokenSelectsFlowAsync(bool? requestAppToken, bool hasSubject)
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        string service = requestAppToken switch
        {
            true => "Exact",
            false => "Obo",
            null => "DefaultFlow"
        };
        string? subject = hasSubject ? CreateJwt("host-user") : null;
        NativeAuthorizationHeaderRequest request = CreateRequest("api://resource/.default", subject: subject, service: service);

        // Act and assert
        if (requestAppToken != true && !hasSubject)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => request.AcquireAsync(environment));
            Assert.Empty(server.Bodies);
        }
        else
        {
            var result = await request.AcquireAsync(environment);
            Assert.True(result.Succeeded);
            Dictionary<string, string> body = Assert.Single(server.Bodies);
            Assert.Equal(requestAppToken == true ? "client_credentials" : "urn:ietf:params:oauth:grant-type:jwt-bearer", body["grant_type"]);
            if (requestAppToken == true)
            {
                Assert.False(body.ContainsKey("assertion"));
            }
            else
            {
                Assert.Equal(subject, body["assertion"]);
                Assert.Equal("on_behalf_of", body["requested_token_use"]);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnnamedHeaderRequestDefaultsToUserFlowAsync(bool hasSubject)
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        NativeAuthorizationHeaderRequest request = CreateRequest(
            "api://resource/.default", subject: hasSubject ? CreateJwt("host-user") : null, service: null);

        // Act and assert
        if (hasSubject)
        {
            var result = await request.AcquireAsync(environment);
            Assert.True(result.Succeeded);
            Assert.Equal("on_behalf_of", Assert.Single(server.Bodies)["requested_token_use"]);
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(() => request.AcquireAsync(environment));
            Assert.Empty(server.Bodies);
        }
    }

    [Theory]
    [InlineData("DefaultFlow")]
    [InlineData("Obo")]
    public async Task LongRunningOboSessionReusesCachedTokenWithoutSubjectAsync(string service)
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        string subject = CreateJwt("host-user");
        NativeAuthorizationHeaderRequest initial = CreateRequest(
            "api://resource/read", subject: subject, service: service, refresh: false, session: "AllocateForMe");

        // Act
        var acquired = await initial.AcquireAsync(environment);
        Assert.False(string.IsNullOrEmpty(initial.SessionKey));
        Assert.NotEqual("AllocateForMe", initial.SessionKey);
        NativeAuthorizationHeaderRequest resumed = CreateRequest(
            "api://resource/read", service: service, refresh: false, session: initial.SessionKey);
        var cached = await resumed.AcquireAsync(environment);

        // Assert
        Assert.True(acquired.Succeeded);
        Assert.True(cached.Succeeded);
        Assert.NotNull(cached.Result);
        Assert.NotNull(cached.Result.Metadata);
        Assert.Equal(AcquiredTokenSource.Cache, cached.Result.Metadata.TokenSource);
        Assert.Equal(initial.SessionKey, resumed.SessionKey);
        Dictionary<string, string> body = Assert.Single(server.Bodies);
        Assert.Equal(subject, body["assertion"]);
        Assert.Equal("on_behalf_of", body["requested_token_use"]);
    }

    [Fact]
    public async Task InvalidAssertionOrClaimsCombinationDoesNotReachTokenEndpointAsync()
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);

        // Act and assert
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateRequest("api://resource/.default", assertion: CreateJwt("wrong-client")).AcquireAsync(environment));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateRequest("api://resource/.default", assertion: CreateJwt(ClientId),
                clientClaims: """{"custom":"value"}""").AcquireAsync(environment));
        Assert.Empty(server.Bodies);
    }

    [Fact]
    public void EmptyManagedIdentityCannotFallBackToConfiguredCertificate()
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        environment.Configuration["DownstreamApis:Exact:AcquireTokenOptions:ManagedIdentity"] = "{}";
        NativeAuthorizationHeaderRequest request = CreateRequest(null, service: "Exact");

        // Act and assert
        Assert.Throws<NotSupportedException>(() => request.CreateAcquisitionContext(environment, allowAnonymous: false));
        Assert.Empty(server.Bodies);
    }

    [Fact]
    public async Task SuccessfulOutcomeOwnsHeaderAndMetadataFromOneAcquisitionAsync()
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        NativeAuthorizationHeaderRequest request = CreateRequest("api://resource/.default");

        // Act
        IntPtr result = await NativeAuthorizationHeaderOperation.RunAsync(request, environment, new EmptyLease(), new NativeLogCallbacks());

        // Assert
        AssertOwnedSuccess(result, request.CorrelationId);
        Assert.Single(server.Bodies);
    }

    [Fact]
    public async Task ClaimsAreDecodedOnceAndDoNotChangeConfiguredDefaultsAsync()
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        const string claims = """{"access_token":{"native_test":{"value":"a+b%25"}}}""";

        // Act
        await CreateRequest("api://resource/.default", claims: WebUtility.UrlEncode(claims)).AcquireAsync(environment);
        await CreateRequest("api://resource/.default").AcquireAsync(environment);

        // Assert
        Assert.Equal(2, server.Bodies.Count);
        Assert.Equal(claims, server.Bodies[0]["claims"]);
        Assert.False(server.Bodies[1].ContainsKey("claims"));
    }

    [Fact]
    public async Task SuppliedClientAssertionsRespectTokenCacheAndForceRefreshAsync()
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        string initialAssertion = CreateJwt(ClientId);
        string cachedAssertion = CreateJwt(ClientId);
        string refreshedAssertion = CreateJwt(ClientId);

        // Act
        var initial = await CreateRequest("api://resource/.default", assertion: initialAssertion, refresh: false).AcquireAsync(environment);
        var cached = await CreateRequest("api://resource/.default", assertion: cachedAssertion, refresh: false).AcquireAsync(environment);
        var refreshed = await CreateRequest("api://resource/.default", assertion: refreshedAssertion, refresh: true).AcquireAsync(environment);

        // Assert
        Assert.True(initial.Succeeded);
        Assert.True(cached.Succeeded);
        Assert.True(refreshed.Succeeded);
        Assert.Equal(AcquiredTokenSource.IdentityProvider, initial.Result!.Metadata!.TokenSource);
        Assert.Equal(AcquiredTokenSource.Cache, cached.Result!.Metadata!.TokenSource);
        Assert.Equal(AcquiredTokenSource.IdentityProvider, refreshed.Result!.Metadata!.TokenSource);
        Assert.Equal(2, server.Bodies.Count);
        Assert.Equal(initialAssertion, server.Bodies[0]["client_assertion"]);
        Assert.Equal(refreshedAssertion, server.Bodies[1]["client_assertion"]);
    }

    private static unsafe void AssertOwnedSuccess(IntPtr pointer, Guid correlationId)
    {
        var result = (NativeDownstreamAuthorizationHeaderResult*)pointer;
        try
        {
            Assert.Equal(200, result->HttpResponseStatusCode);
            Assert.Equal("Bearer access-token", System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)result->AuthorizationHeader));
            Assert.Equal(correlationId.ToString("D"), System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)result->CorrelationId));
            using JsonDocument metadata = JsonDocument.Parse(System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)result->Metadata)!);
            Assert.Equal("IdentityProvider", metadata.RootElement.GetProperty("tokenSource").GetString());
            Assert.Equal(JsonValueKind.String, metadata.RootElement.GetProperty("cacheRefreshReason").ValueKind);
            Assert.Equal(JsonValueKind.String, metadata.RootElement.GetProperty("cacheLevel").ValueKind);
            Assert.Equal(JsonValueKind.Number, metadata.RootElement.GetProperty("durationTotalInMs").ValueKind);
            Assert.True(metadata.RootElement.GetProperty("expiresOn").GetDateTimeOffset() > DateTimeOffset.UtcNow);
            Assert.False(metadata.RootElement.TryGetProperty("refreshOn", out _));
            Assert.False(metadata.RootElement.TryGetProperty("tenantId", out _));
            Assert.False(metadata.RootElement.TryGetProperty("tokenType", out _));
            Assert.True(result->ErrorDescription is null);
            Assert.Equal(IntPtr.Zero, result->BindingCertificate);
        }
        finally
        {
            delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void> free = &Entrypoint.IdWebFreeDownstreamAuthorizationHeaderResult;
            free(result);
        }
    }

    private sealed class EmptyLease : IDisposable
    {
        public void Dispose() { }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(256, false)]
    [InlineData(-1, true)]
    public unsafe void ForceRefreshUsesNativeBooleanRepresentation(int value, bool expected)
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        byte[] name = Encoding.UTF8.GetBytes("Exact\0");
        NativeDownstreamAuthorizationHeaderInput input = default;
        int offset = (int)System.Runtime.InteropServices.Marshal.OffsetOf<NativeDownstreamApiOptionsOverrides>(
            nameof(NativeDownstreamApiOptionsOverrides.FmiPath)) + IntPtr.Size;
        *(int*)((byte*)&input.Overrides + offset) = value;

        fixed (byte* service = name)
        {
            // Act
            var acquisitionContext = NativeAuthorizationHeaderRequest.Read(null, &input, service, out _)
                .CreateAcquisitionContext(environment, allowAnonymous: false);

            // Assert
            Assert.Equal(expected ? 1 : 0, acquisitionContext.TokenOptions.ForceRefresh ? 1 : 0);
            Assert.Equal(offset + IntPtr.Size,
                (int)System.Runtime.InteropServices.Marshal.OffsetOf<NativeDownstreamApiOptionsOverrides>(
                    nameof(NativeDownstreamApiOptionsOverrides.Reserved1)));
        }
    }

    [Fact]
    public async Task TokenEndpointFailureReturnsSdkDiagnosticJsonAsync()
    {
        // Arrange
        using var server = new TokenServer
        {
            TokenResponse = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("""
                    {"error":"invalid_client","error_description":"synthetic failure","suberror":"native_test",
                     "error_codes":[700027],"correlation_id":"12345678-1234-1234-1234-123456789012"}
                    """, Encoding.UTF8, "application/json"),
            }),
        };
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);

        // Act
        IntPtr result = await NativeAuthorizationHeaderOperation.RunAsync(
            CreateRequest("api://resource/.default"), environment, new EmptyLease(), new NativeLogCallbacks());

        // Assert
        AssertOwnedTokenEndpointFailure(result);
        Assert.Single(server.Bodies);
    }

    private static unsafe void AssertOwnedTokenEndpointFailure(IntPtr pointer)
    {
        var result = (NativeDownstreamAuthorizationHeaderResult*)pointer;
        try
        {
            Assert.Equal(502, result->HttpResponseStatusCode);
            Assert.True(result->AuthorizationHeader is null);
            Assert.True(result->Metadata is null);
            using JsonDocument failure = JsonDocument.Parse(
                System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)result->FailureDetails)!);
            Assert.Equal("invalid_client", failure.RootElement.GetProperty("errorCode").GetString());
            Assert.Equal("native_test", failure.RootElement.GetProperty("subError").GetString());
            Assert.Equal(401, failure.RootElement.GetProperty("statusCode").GetInt32());
            Assert.Equal("700027", failure.RootElement.GetProperty("serviceErrorCodes")[0].GetString());
            Assert.False(failure.RootElement.TryGetProperty("claims", out _));
            Assert.False(failure.RootElement.TryGetProperty("tokenEndpointStatusCode", out _));
        }
        finally
        {
            delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void> free = &Entrypoint.IdWebFreeDownstreamAuthorizationHeaderResult;
            free(result);
        }
    }

    internal static NativeEnvironment CreateEnvironment(string certificate, TokenServer server)
    {
        string json = $$"""
            {
              "AzureAd": {
                "Instance": "https://login.microsoftonline.com/",
                "TenantId": "{{Tenant}}",
                "ClientId": "{{ClientId}}",
                "ClientCredentials": [{"SourceType":"Base64Encoded","Base64EncodedValue":"{{certificate}}"}]
              },
              "OtherIdentity": {
                "Name": "Other",
                "Instance": "https://login.microsoftonline.com/",
                "TenantId": "{{Tenant}}",
                "ClientId": "{{AlternateClientId}}",
                "ClientCredentials": [{"SourceType":"Base64Encoded","Base64EncodedValue":"{{certificate}}"}]
              },
              "DownstreamApis": {
                "Exact": {"Scopes":["api://resource/.default"],"RequestAppToken":true,
                  "BaseUrl":"https://api.example.test/v1/","RelativePath":"original","HttpMethod":"POST"
                },
                "Alternate": {"Scopes":["api://resource/.default"],"RequestAppToken":true,
                  "AcquireTokenOptions":{"AuthenticationOptionsName":"Other"}
                },
                "WrongCase": {"Scopes":["api://resource/.default"],"RequestAppToken":true,
                  "AcquireTokenOptions":{"AuthenticationOptionsName":"other"}
                },
                "Obo": {"Scopes":["api://resource/read"],"RequestAppToken":false,
                  "BaseUrl":"https://api.example.test/v1/","RelativePath":"user"
                },
                "DefaultFlow": {"Scopes":["api://resource/.default"],
                  "BaseUrl":"https://api.example.test/v1/","RelativePath":"user"
                },
                "Anonymous": {"BaseUrl":"https://api.example.test/v1/","RelativePath":"public"},
                "Unsupported": {"Scopes":["api://resource/.default"],"RequestAppToken":true,
                  "BaseUrl":"https://api.example.test/","ProtocolScheme":"PoP"
                },
                "MtlsPop": {"Scopes":["api://resource/.default"],"RequestAppToken":true,
                  "BaseUrl":"https://api.example.test/","ProtocolScheme":"mtls_pop",
                  "ExtraHeaderParameters":{"x-ms-tokenboundauth":"true"}
                }
              }
            }
            """;
        var environment = new NativeEnvironment(json, "AzureAd", new NativeLogCallbacks());
        try
        {
            var options = environment.Services.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>();
            foreach (string name in environment.DownstreamApiNames.Prepend(Options.DefaultName))
            {
                options.Get(name).HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = server);
            }

            return environment;
        }
        catch
        {
            environment.Dispose();
            throw;
        }
    }

    internal static string CreateCertificate()
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=NativeTest", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return Convert.ToBase64String(certificate.Export(X509ContentType.Pkcs12));
    }

    internal static string CreateJwt(string subject)
    {
        static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return Encode("""{"alg":"RS256","typ":"JWT"}""") + "." +
            Encode($$"""{"iss":"{{subject}}","sub":"{{subject}}","tid":"{{Tenant}}","oid":"user-object","exp":{{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}},"jti":"{{Guid.NewGuid()}}"}""") + ".c2lnbmF0dXJl";
    }

    [Fact]
    public async Task LargeScopesAndUtf8ClaimsReachTokenEndpointAsync()
    {
        // Arrange
        string scope = "api://" + new string('s', 8 * 1024) + "/.default";
        string claims = "{\"access_token\":{\"large\":{\"value\":\"" + new string('\u00E9', 1024 * 1024) + "\"}}}";
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);

        // Act
        await CreateRequest(scope, claims: claims).AcquireAsync(environment);

        // Assert
        Dictionary<string, string> body = Assert.Single(server.Bodies);
        Assert.Equal(scope, body["scope"]);
        Assert.Equal(claims, body["claims"]);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, -1)]
    [InlineData(false, 257)]
    public unsafe void ZeroCountOrNullArrayInheritsConfiguredScopes(bool suppliedArray, int count)
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        byte[] name = Encoding.UTF8.GetBytes("Exact\0");
        byte* scope = null;
        fixed (byte* service = name)
        {
            NativeDownstreamAuthorizationHeaderInput input = default;
            input.Overrides.Scopes = suppliedArray ? &scope : null;
            input.Overrides.ScopesCount = count;

            // Act
            var acquisitionContext = NativeAuthorizationHeaderRequest.Read(null, &input, service, out _)
                .CreateAcquisitionContext(environment, allowAnonymous: false);

            // Assert
            Assert.Equal("api://resource/.default", Assert.Single(acquisitionContext.DownstreamOptions.Scopes!));
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(257)]
    public unsafe void ScopeArrayRejectsCountsOutsideNativeLimit(int count)
    {
        // Arrange
        byte* scope = null;
        NativeDownstreamAuthorizationHeaderInput input = default;
        input.Overrides.Scopes = &scope;
        input.Overrides.ScopesCount = count;
        IntPtr pointer = (IntPtr)(&input);

        // Act and assert
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NativeAuthorizationHeaderRequest.Read(null, (NativeDownstreamAuthorizationHeaderInput*)pointer, null, out _));
    }

    [Fact]
    public async Task NativeScopeArraySupports256EntriesAsync()
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        string[] scopes = Enumerable.Range(0, 256).Select(i => "api://resource/scope" + i).ToArray();

        // Act
        await CreateScopeArrayRequest(scopes, CreateJwt("host-user")).AcquireAsync(environment);

        // Assert
        string[] sentScopes = Assert.Single(server.Bodies)["scope"].Split(' ');
        foreach (string scope in scopes)
        {
            Assert.Contains(sentScopes, value => value == scope);
        }
    }

    [Fact]
    public async Task ConfiguredScopesAreNotCappedByNativeArrayLimitAsync()
    {
        // Arrange
        using var server = new TokenServer();
        using NativeEnvironment environment = CreateEnvironment(CreateCertificate(), server);
        string[] scopes = Enumerable.Range(0, 257).Select(i => "api://resource/scope" + i).ToArray();
        environment.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.Identity.Abstractions.DownstreamApiOptions>>()
            .Get("Obo").Scopes = scopes;

        // Act
        await CreateRequest(null, subject: CreateJwt("host-user"), service: "Obo").AcquireAsync(environment);

        // Assert
        string[] sentScopes = Assert.Single(server.Bodies)["scope"].Split(' ');
        foreach (string scope in scopes)
        {
            Assert.Contains(sentScopes, value => value == scope);
        }
    }

    private static unsafe NativeAuthorizationHeaderRequest CreateScopeArrayRequest(string[] scopes, string subject)
    {
        byte[] subjectBytes = Encoding.UTF8.GetBytes(subject + '\0');
        var pins = new GCHandle[scopes.Length];
        byte** pointers = stackalloc byte*[scopes.Length];
        try
        {
            for (int i = 0; i < scopes.Length; i++)
            {
                pins[i] = GCHandle.Alloc(Encoding.UTF8.GetBytes(scopes[i] + '\0'), GCHandleType.Pinned);
                pointers[i] = (byte*)pins[i].AddrOfPinnedObject();
            }

            fixed (byte* subjectPointer = subjectBytes)
            {
                NativeDownstreamAuthorizationHeaderInput input = default;
                input.Overrides.Scopes = pointers;
                input.Overrides.ScopesCount = scopes.Length;
                NativeValidationResult context = default;
                context.HttpResponseStatusCode = 200;
                context.SubjectToken = subjectPointer;
                return NativeAuthorizationHeaderRequest.Read(&context, &input, null, out _);
            }
        }
        finally
        {
            foreach (GCHandle pin in pins)
            {
                if (pin.IsAllocated)
                {
                    pin.Free();
                }
            }
        }
    }

    internal static unsafe NativeAuthorizationHeaderRequest CreateRequest(string? scope, string? subject = null, string? tenant = null,
        string? certificate = null, string? clientId = null, string? assertion = null, string? clientClaims = null,
        string? service = "Exact", string? claims = null, bool refresh = true, string? session = null)
    {
        static byte[]? Encode(string? value) => value is null ? null : Encoding.UTF8.GetBytes(value + "\0");
        fixed (byte* scopePointer = Encode(scope))
        fixed (byte* subjectPointer = Encode(subject))
        fixed (byte* tenantPointer = Encode(tenant))
        fixed (byte* certificatePointer = Encode(certificate))
        fixed (byte* clientIdPointer = Encode(clientId))
        fixed (byte* assertionPointer = Encode(assertion))
        fixed (byte* clientClaimsPointer = Encode(clientClaims))
        fixed (byte* servicePointer = Encode(service))
        fixed (byte* claimsPointer = Encode(claims))
        fixed (byte* sessionPointer = Encode(session))
        {
            byte* scopeValue = scopePointer;
            NativeDownstreamAuthorizationHeaderInput input = default;
            input.Overrides.Scopes = scope is null ? null : &scopeValue;
            input.Overrides.ScopesCount = scope is null ? 0 : 1;
            input.Overrides.ForceRefresh = refresh;
            input.Overrides.ClaimsJson = claimsPointer;
            input.Overrides.Tenant = tenantPointer;
            input.Overrides.ManagedIdentityBase64encodedCertificate = certificatePointer;
            input.Overrides.ManagedIdentityClientId = clientIdPointer;
            input.Overrides.SignedClientAssertion = assertionPointer;
            input.Overrides.ClientAssertionClaims = clientClaimsPointer;
            input.Overrides.LongRunningWebApiSessionKey = sessionPointer;
            NativeValidationResult context = default;
            context.HttpResponseStatusCode = 200;
            context.SubjectToken = subjectPointer;
            return NativeAuthorizationHeaderRequest.Read(subject is null ? null : &context, &input, servicePointer, out _);
        }
    }

    internal sealed class TokenServer : HttpMessageHandler
    {
        private readonly object _lock = new();

        internal List<Dictionary<string, string>> Bodies { get; } = new();
        internal List<string> TokenUrls { get; } = new();
        internal List<DownstreamRequest> DownstreamRequests { get; } = new();
        internal Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? DownstreamResponse { get; set; }
        internal Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? TokenResponse { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.AbsoluteUri;
            string json;
            if (request.RequestUri.Host == "api.example.test")
            {
                string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
                lock (_lock)
                {
                    DownstreamRequests.Add(new DownstreamRequest(
                        url, request.Method.Method, request.Headers.Authorization?.ToString(), body,
                        request.Content?.Headers.ContentType?.ToString(), request.Headers.Accept.ToString()));
                }

                return DownstreamResponse is null
                    ? new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("""{"accepted":true}""") }
                    : await DownstreamResponse(request, cancellationToken);
            }

            if (request.Method == HttpMethod.Post)
            {
                string form = await request.Content!.ReadAsStringAsync(cancellationToken);
                var values = form.Split('&').Select(part => part.Split('=', 2))
                    .ToDictionary(part => WebUtility.UrlDecode(part[0]), part => WebUtility.UrlDecode(part[1]));
                lock (_lock)
                {
                    Bodies.Add(values);
                    TokenUrls.Add(url);
                }

                if (TokenResponse is not null)
                {
                    return await TokenResponse(request, cancellationToken);
                }

                json = $$"""{"access_token":"access-token","token_type":"Bearer","expires_in":3600,"scope":"{{JsonEncodedText.Encode(values["scope"])}}","client_info":"eyJ1aWQiOiJ1c2VyLW9iamVjdCIsInV0aWQiOiIyMjIyMjIyMi0yMjIyLTIyMjItMjIyMi0yMjIyMjIyMjIyMjIifQ"}""";
            }
            else if (url.Contains("/discovery/instance", StringComparison.Ordinal))
            {
                string? authorizationEndpoint = request.RequestUri.Query.TrimStart('?').Split('&')
                    .Select(part => part.Split('=', 2))
                    .Where(part => part.Length == 2 && part[0] == "authorization_endpoint")
                    .Select(part => WebUtility.UrlDecode(part[1])).FirstOrDefault();
                string discoveryTenant = authorizationEndpoint is null ? Tenant
                    : new Uri(authorizationEndpoint).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[0];
                json = $$"""{"tenant_discovery_endpoint":"https://login.microsoftonline.com/{{discoveryTenant}}/v2.0/.well-known/openid-configuration","metadata":[{"preferred_network":"login.microsoftonline.com","preferred_cache":"login.microsoftonline.com","aliases":["login.microsoftonline.com"]}]}""";
            }
            else
            {
                string discoveryTenant = request.RequestUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[0];
                json = $$"""{"authorization_endpoint":"https://login.microsoftonline.com/{{discoveryTenant}}/oauth2/v2.0/authorize","token_endpoint":"https://login.microsoftonline.com/{{discoveryTenant}}/oauth2/v2.0/token","issuer":"https://login.microsoftonline.com/{{discoveryTenant}}/v2.0","jwks_uri":"https://login.microsoftonline.com/{{discoveryTenant}}/discovery/v2.0/keys"}""";
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }

    }

    internal sealed record DownstreamRequest(string Url, string Method, string? Authorization, string? Body, string? ContentType, string Accept);
}
