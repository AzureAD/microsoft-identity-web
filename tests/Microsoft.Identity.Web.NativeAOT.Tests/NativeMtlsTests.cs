// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web.TokenCacheProviders;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public sealed class NativeMtlsTests
{
    [Fact]
    public void RetiringEnvironmentDoesNotDisposeReplacementMtlsClient()
    {
        // Arrange
        using var server = CreateTokenServer();
        string encodedCertificate = NativeHeaderAcquisitionTests.CreateCertificate();
        using NativeEnvironment retired = NativeHeaderAcquisitionTests.CreateEnvironment(encodedCertificate, server);
        using NativeEnvironment replacement = NativeHeaderAcquisitionTests.CreateEnvironment(encodedCertificate, server);
        using X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12(
            Convert.FromBase64String(encodedCertificate), null, X509KeyStorageFlags.EphemeralKeySet);
        var retiredFactory = Assert.IsAssignableFrom<IMsalMtlsHttpClientFactory>(
            retired.Services.GetRequiredService<IMsalHttpClientFactory>());
        var replacementFactory = Assert.IsAssignableFrom<IMsalMtlsHttpClientFactory>(
            replacement.Services.GetRequiredService<IMsalHttpClientFactory>());
        HttpClient retiredClient = retiredFactory.GetHttpClient(certificate);
        HttpClient replacementClient = replacementFactory.GetHttpClient(certificate);

        // Act
        retired.Dispose();

        // Assert
        retiredClient.CancelPendingRequests();
        replacementClient.CancelPendingRequests();
        Assert.Same(replacementClient, replacementFactory.GetHttpClient(certificate));
        Assert.Same(retiredClient, replacementClient);
    }

    [Fact]
    public async Task BoundHeaderUsesManagedAcquisitionAndIndependentCertificateOwnershipAsync()
    {
        // Arrange
        using var server = CreateTokenServer();
        using var factory = new MtlsFactory(server);
        string encodedCertificate = NativeHeaderAcquisitionTests.CreateCertificate();
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(encodedCertificate, server);
        await SeedBoundTokenAsync(environment, encodedCertificate, factory);

        // Act
        Header result = ReadAndFree(await NativeAuthorizationHeaderOperation.RunAsync(
            NativeHeaderAcquisitionTests.CreateRequest(null, service: "MtlsPop", refresh: false),
            environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        try
        {
            Assert.Equal(200, result.Status);
            Assert.Equal("mtls_pop access-token", result.Authorization);
            Assert.Single(server.Bodies);
            Assert.NotEmpty(factory.Certificates);
            string thumbprint = factory.Certificates[0];
            environment.Dispose();
            if (OperatingSystem.IsWindows())
            {
                Assert.NotEqual(IntPtr.Zero, result.Certificate);
                using var certificate = new X509Certificate2(result.Certificate);
                Assert.Equal(thumbprint, certificate.Thumbprint);
                AssertCanSign(certificate);
            }
            else
            {
                Assert.Equal(IntPtr.Zero, result.Certificate);
            }
        }
        finally
        {
            NativeBindingCertificate.Free(result.Certificate);
        }
    }

    [Fact]
    public async Task BoundHttpRejectsAnonymousFallbackBeforeTransportAsync()
    {
        // Arrange
        using var server = CreateTokenServer();
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);
        environment.Services.GetRequiredService<IOptionsMonitor<DownstreamApiOptions>>().Get("MtlsPop").Scopes = [];

        // Act
        IntPtr pointer = await NativeDownstreamApiOperation.RunAsync(
            CreateHttpRequest(), environment, new Lease(), new NativeLogCallbacks());

        // Assert
        AssertHttpFailureAndFree(pointer);
        Assert.Empty(server.Bodies);
        Assert.Empty(server.DownstreamRequests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BearerAndBoundTokensHaveSeparateManagedCacheEntriesAsync(bool boundFirst)
    {
        // Arrange
        using var server = CreateTokenServer();
        using var factory = new MtlsFactory(server);
        string encodedCertificate = NativeHeaderAcquisitionTests.CreateCertificate();
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(encodedCertificate, server);
        await SeedBoundTokenAsync(environment, encodedCertificate, factory);
        string[] services = boundFirst ? ["MtlsPop", "Exact"] : ["Exact", "MtlsPop"];

        // Act
        foreach (string service in services)
        {
            await NativeHeaderAcquisitionTests.CreateRequest(null, service: service, refresh: false).AcquireAsync(environment);
        }

        var cached = await NativeHeaderAcquisitionTests.CreateRequest(null, service: "MtlsPop", refresh: false).AcquireAsync(environment);

        // Assert
        Assert.Equal(2, server.Bodies.Count);
        Assert.Equal(AcquiredTokenSource.Cache, cached.Result!.Metadata!.TokenSource);
        Assert.NotNull(cached.Result.BindingCertificate);
        Assert.Equal("mtls_pop access-token", cached.Result.AuthorizationHeaderValue);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task BoundAcquisitionRejectsUserAnonymousAndAssertionOnlyRequestsAsync(bool app, bool anonymous, bool assertion)
    {
        // Arrange
        using var server = CreateTokenServer();
        using NativeEnvironment environment = NativeHeaderAcquisitionTests.CreateEnvironment(
            NativeHeaderAcquisitionTests.CreateCertificate(), server);
        DownstreamApiOptions options = environment.Services.GetRequiredService<IOptionsMonitor<DownstreamApiOptions>>().Get("MtlsPop");
        options.Scopes = anonymous ? [] : options.Scopes;
        options.RequestAppToken = app;

        NativeAuthorizationHeaderRequest request = NativeHeaderAcquisitionTests.CreateRequest(
            null, subject: app ? null : NativeHeaderAcquisitionTests.CreateJwt("user"), service: "MtlsPop",
            assertion: assertion ? NativeHeaderAcquisitionTests.CreateJwt("11111111-1111-1111-1111-111111111111") : null);

        // Act
        Header result = ReadAndFree(await NativeAuthorizationHeaderOperation.RunAsync(
            request, environment, new Lease(), new NativeLogCallbacks()));

        // Assert
        Assert.Equal(400, result.Status);
        Assert.Null(result.Authorization);
        Assert.Equal(IntPtr.Zero, result.Certificate);
        Assert.Empty(server.Bodies);
    }

    [Theory]
    [InlineData("")]
    [InlineData("33333333-3333-3333-3333-333333333333")]
    public void ManagedIdentityBindingOptionsReachManagedAcquisition(string clientId)
    {
        // Arrange
        string identity = clientId.Length == 0 ? "{}" : $$"""{"UserAssignedClientId":"{{clientId}}"}""";
        using var environment = new NativeEnvironment($$"""
            {
              "AzureAd": {
                "ManagedIdentity": {}
              },
              "DownstreamApis": {
                "MtlsPop": {
                  "Scopes": ["api://resource/.default"],
                  "RequestAppToken": true,
                  "ProtocolScheme": "MTLS_POP",
                  "AcquireTokenOptions": {
                    "ManagedIdentity": {{identity}}
                  }
                }
              }
            }
            """, "AzureAd", new NativeLogCallbacks());

        // Act
        NativeAcquisitionContext context = NativeHeaderAcquisitionTests.CreateRequest(null, service: "MtlsPop")
            .CreateAcquisitionContext(environment, allowAnonymous: false);

        // Assert
        Assert.Equal("MTLS_POP", context.DownstreamOptions.ProtocolScheme);
        Assert.True(context.DownstreamOptions.RequestAppToken);
        Assert.NotNull(context.TokenOptions.ManagedIdentity);
        Assert.Equal(clientId.Length == 0 ? null : clientId, context.TokenOptions.ManagedIdentity.UserAssignedClientId);
    }

    [Fact]
    public void DuplicatedEphemeralCertificateRetainsPrivateKeyAfterManagedDisposal()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Arrange
        byte[] bytes = Convert.FromBase64String(NativeHeaderAcquisitionTests.CreateCertificate());
        IntPtr context = IntPtr.Zero;
        try
        {
            // Act
            using (X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12(bytes, null, X509KeyStorageFlags.EphemeralKeySet))
            {
                context = NativeBindingCertificate.Duplicate(certificate);
            }

            // Assert
            using var duplicate = new X509Certificate2(context);
            AssertCanSign(duplicate);
        }
        finally
        {
            NativeBindingCertificate.Free(context);
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static void AssertCanSign(X509Certificate2 certificate)
    {
        using RSA? key = certificate.GetRSAPrivateKey();
        using RSA? publicKey = certificate.GetRSAPublicKey();
        Assert.NotNull(key);
        Assert.NotNull(publicKey);
        byte[] data = Encoding.UTF8.GetBytes("native mTLS certificate ownership");
        byte[] signature = key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        Assert.True(publicKey.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    private static async Task SeedBoundTokenAsync(NativeEnvironment environment, string encodedCertificate, IMsalHttpClientFactory factory)
    {
        byte[] bytes = Convert.FromBase64String(encodedCertificate);
        try
        {
            using X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12(bytes, null, X509KeyStorageFlags.EphemeralKeySet);
            MicrosoftIdentityApplicationOptions options = environment.Services.GetRequiredService<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>().CurrentValue;
            IConfidentialClientApplication client = ConfidentialClientApplicationBuilder.Create(options.ClientId)
                .WithAuthority(options.Instance + options.TenantId)
                .WithCertificate(certificate)
                .WithHttpClientFactory(factory)
                .Build();
            environment.Services.GetRequiredService<IMsalTokenCacheProvider>().Initialize(client.AppTokenCache);
            await client.AcquireTokenForClient(["api://resource/.default"]).WithMtlsProofOfPossession().ExecuteAsync();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static NativeHeaderAcquisitionTests.TokenServer CreateTokenServer()
    {
        var server = new NativeHeaderAcquisitionTests.TokenServer();
        server.TokenResponse = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""
                {"access_token":"access-token","token_type":"{{server.Bodies[^1].GetValueOrDefault("token_type", "Bearer")}}","expires_in":3600}
                """, Encoding.UTF8, "application/json"),
        });
        return server;
    }

    private static unsafe NativeDownstreamApiRequest CreateHttpRequest()
    {
        byte[] name = Encoding.UTF8.GetBytes("MtlsPop\0");
        fixed (byte* service = name)
        {
            NativeDownstreamApiInput input = default;
            return NativeDownstreamApiRequest.Read(null, &input, service, out _);
        }
    }

    private static unsafe Header ReadAndFree(IntPtr pointer)
    {
        var result = (NativeDownstreamAuthorizationHeaderResult*)pointer;
        try
        {
            return new Header(result->HttpResponseStatusCode, Marshal.PtrToStringUTF8((IntPtr)result->AuthorizationHeader), result->BindingCertificate);
        }
        finally
        {
            delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void> free = &Entrypoint.IdWebFreeDownstreamAuthorizationHeaderResult;
            free(result);
        }
    }

    private static unsafe void AssertHttpFailureAndFree(IntPtr pointer)
    {
        var result = (NativeDownstreamApiResult*)pointer;
        try
        {
            Assert.Equal(400, result->HttpResponseStatusCode);
            Assert.True(result->DownstreamApiResult is null);
        }
        finally
        {
            delegate* unmanaged<NativeDownstreamApiResult*, void> free = &Entrypoint.IdWebFreeDownstreamApiResult;
            free(result);
        }
    }

    private sealed class MtlsFactory(NativeHeaderAcquisitionTests.TokenServer server) : IMsalMtlsHttpClientFactory, IDisposable
    {
        private readonly HttpClient _client = new(server, disposeHandler: false);
        internal List<string> Certificates { get; } = new();
        public HttpClient GetHttpClient() => _client;
        public HttpClient GetHttpClient(X509Certificate2 certificate)
        {
            if (certificate is not null)
            {
                Assert.True(certificate.HasPrivateKey);
                Certificates.Add(certificate.Thumbprint);
            }

            return _client;
        }

        public void Dispose() => _client.Dispose();
    }

    private sealed class Lease : IDisposable
    {
        public void Dispose() { }
    }

    private sealed record Header(int Status, string? Authorization, IntPtr Certificate);
}
