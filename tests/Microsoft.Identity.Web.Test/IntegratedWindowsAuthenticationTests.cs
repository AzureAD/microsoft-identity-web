// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web.Test.Common;
using Microsoft.Identity.Web.Test.Common.Mocks;
using Microsoft.Identity.Web.TestOnly;
using Microsoft.Identity.Web.TokenCacheProviders;
using NSubstitute;
using Xunit;

namespace Microsoft.Identity.Web.Test;

[Collection(nameof(TokenAcquirerFactorySingletonProtection))]
public class IntegratedWindowsAuthenticationTests
{
    private const string Tenant = "10c419d4-4a50-45b2-aa4e-919fb84df24f";
    private const string Scope = "https://graph.microsoft.com/User.Read";
    private const string Username = "user@contoso.com";
    private const string FederationEndpoint = "https://federation.contoso.com/adfs/services/trust/13/windowstransport";

    [Theory]
    [InlineData(false, "urn:ietf:params:oauth:grant-type:saml1_1-bearer")]
    [InlineData(true, "urn:ietf:params:oauth:grant-type:saml2-bearer")]
    public async Task Iwa_ExchangesFederationAssertionForOAuthToken(bool useSaml2, string expectedGrantType)
    {
        // Arrange
        using var httpFactory = new WindowsAuthenticationHttpClientFactory();
        ITokenAcquirer tokenAcquirer = CreateTokenAcquirer(httpFactory);
        MockHttpMessageHandler tokenHandler = AddFederatedResponses(httpFactory, useSaml2: useSaml2);

        // Act
        AcquireTokenResult result = await tokenAcquirer.GetTokenForUserAsync(
            new[] { Scope }, new AcquireTokenOptions().WithIntegratedWindowsAuthentication(Username));

        // Assert
        Assert.Equal("header.payload.signature", result.AccessToken);
        Assert.Equal(expectedGrantType, tokenHandler.ActualRequestPostData["grant_type"]);
        Assert.True(tokenHandler.ActualRequestPostData.ContainsKey("assertion"));
    }

    [Fact]
    public async Task Iwa_UsesPublicClientAndConfiguredCacheWithoutClientCredentials()
    {
        // Arrange
        using var httpFactory = new WindowsAuthenticationHttpClientFactory();
        var cacheProvider = Substitute.For<IMsalTokenCacheProvider>();
        ITokenAcquirer tokenAcquirer = CreateTokenAcquirer(httpFactory, cacheProvider: cacheProvider);
        MockHttpMessageHandler tokenHandler = AddFederatedResponses(httpFactory);
        Guid correlationId = Guid.NewGuid();
        AcquireTokenOptions options = new AcquireTokenOptions
        {
            Claims = """{"access_token":{"essential":true}}""",
            CorrelationId = correlationId,
            ExtraQueryParameters = new Dictionary<string, string> { ["test_query"] = "value" },
        }.WithIntegratedWindowsAuthentication(Username);

        // Act
        AcquireTokenResult result = await tokenAcquirer.GetTokenForUserAsync(new[] { Scope }, options);

        // Assert
        Assert.Equal("header.payload.signature", result.AccessToken);
        Assert.Equal("urn:ietf:params:oauth:grant-type:saml1_1-bearer", tokenHandler.ActualRequestPostData["grant_type"]);
        Assert.Equal(options.Claims, tokenHandler.ActualRequestPostData["claims"]);
        Assert.False(tokenHandler.ActualRequestPostData.ContainsKey("client_secret"));
        Assert.False(tokenHandler.ActualRequestPostData.ContainsKey("client_assertion"));
        Assert.Contains("test_query=value", tokenHandler.ActualRequestMessage.RequestUri!.Query, StringComparison.Ordinal);
        Assert.Equal(correlationId.ToString(), Assert.Single(tokenHandler.ActualRequestMessage.Headers.GetValues("client-request-id")));
        cacheProvider.Received(1).Initialize(Arg.Any<ITokenCache>());
    }

    [Fact]
    public async Task Iwa_KeepsPublicClientCachesIsolatedAcrossWindowsIdentities()
    {
        // Arrange
        using var httpFactory = new WindowsAuthenticationHttpClientFactory();
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        ITokenAcquirer tokenAcquirer = CreateTokenAcquirer(httpFactory, memoryCache: memoryCache);
        AddFederatedResponses(httpFactory, "first-user", Username);
        AddFederatedResponses(httpFactory, "second-user", "another@contoso.com");

        // Act
        await tokenAcquirer.GetTokenForUserAsync(new[] { Scope }, new AcquireTokenOptions().WithIntegratedWindowsAuthentication(Username));
        await tokenAcquirer.GetTokenForUserAsync(new[] { Scope }, new AcquireTokenOptions().WithIntegratedWindowsAuthentication("another@contoso.com"));

        // Assert
        Assert.True(memoryCache.TryGetValue($"first-user.{Tenant}", out byte[]? firstCache));
        Assert.True(memoryCache.TryGetValue($"second-user.{Tenant}", out byte[]? secondCache));
        Assert.DoesNotContain("second-user", Encoding.UTF8.GetString(firstCache!), StringComparison.Ordinal);
        Assert.DoesNotContain("first-user", Encoding.UTF8.GetString(secondCache!), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Iwa_SurfacesInteractionRequiredWithoutFallingBack()
    {
        // Arrange
        using var httpFactory = new WindowsAuthenticationHttpClientFactory();
        ITokenAcquirer tokenAcquirer = CreateTokenAcquirer(httpFactory);
        MockHttpMessageHandler tokenHandler = AddFederatedResponses(httpFactory);
        tokenHandler.ResponseMessage = new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""
                {"error":"invalid_grant","error_description":"User interaction is required.","suberror":"basic_action"}
                """),
        };

        // Act
        var exception = await Assert.ThrowsAsync<MicrosoftIdentityWebChallengeUserException>(() =>
            tokenAcquirer.GetTokenForUserAsync(new[] { Scope }, new AcquireTokenOptions().WithIntegratedWindowsAuthentication(Username)));

        // Assert
        Assert.IsType<MsalUiRequiredException>(exception.InnerException);
    }

    [Theory]
    [InlineData("common")]
    [InlineData("consumers")]
    public async Task Iwa_RejectsUnsupportedAuthorityBeforeSendingRequests(string tenant)
    {
        // Arrange
        using var httpFactory = new WindowsAuthenticationHttpClientFactory();
        ITokenAcquirer tokenAcquirer = CreateTokenAcquirer(httpFactory, tenant);

        // Act
        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            tokenAcquirer.GetTokenForUserAsync(new[] { Scope }, new AcquireTokenOptions().WithIntegratedWindowsAuthentication(Username)));

        // Assert
        Assert.Contains("tenant-specific or organizations", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Iwa_HonorsTenantOverrideAndNamedConfiguration()
    {
        // Arrange
        using var httpFactory = new WindowsAuthenticationHttpClientFactory();
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        ITokenAcquirer tokenAcquirer = CreateTokenAcquirer(httpFactory, "common", "WindowsApp", memoryCache: memoryCache);
        MockHttpMessageHandler handler = AddFederatedResponses(httpFactory);
        AcquireTokenOptions options = new AcquireTokenOptions
        {
            Tenant = Tenant,
            AuthenticationOptionsName = "WindowsApp",
        }.WithIntegratedWindowsAuthentication(Username);

        // Act
        await tokenAcquirer.GetTokenForUserAsync(new[] { Scope }, options);

        // Assert
        Assert.Equal($"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/token",
            handler.ActualRequestMessage.RequestUri!.GetLeftPart(UriPartial.Path));
        Assert.True(memoryCache.TryGetValue($"{TestConstants.Uid}.{Tenant}", out byte[]? cacheBytes));
        Assert.NotEmpty(cacheBytes!);
    }

    [Fact]
    public async Task Iwa_HonorsCancellationBeforeSendingRequests()
    {
        // Arrange
        using var httpFactory = new WindowsAuthenticationHttpClientFactory();
        ITokenAcquirer tokenAcquirer = CreateTokenAcquirer(httpFactory);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            tokenAcquirer.GetTokenForUserAsync(new[] { Scope },
                new AcquireTokenOptions().WithIntegratedWindowsAuthentication(Username),
                cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task Iwa_RejectsConflictingAcquisitionOptions()
    {
        // Arrange
        using var httpFactory = new WindowsAuthenticationHttpClientFactory();
        ITokenAcquirer tokenAcquirer = CreateTokenAcquirer(httpFactory);
        AcquireTokenOptions options = new AcquireTokenOptions { PopPublicKey = "key" }
            .WithIntegratedWindowsAuthentication(Username);

        // Act & Assert
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            tokenAcquirer.GetTokenForUserAsync(new[] { Scope }, options));
    }

    [Fact]
    public async Task Iwa_RejectsAppOnlyAcquisitionRatherThanIgnoringSelection()
    {
        // Arrange
        using var httpFactory = new WindowsAuthenticationHttpClientFactory();
        ITokenAcquirer tokenAcquirer = CreateTokenAcquirer(httpFactory);

        // Act & Assert
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            tokenAcquirer.GetTokenForAppAsync("https://graph.microsoft.com/.default",
                new AcquireTokenOptions().WithIntegratedWindowsAuthentication(Username)));
    }

    [Fact]
    public void Iwa_LegacyOptionsClonePreservesExplicitSelectionWithoutSharingDictionary()
    {
        // Arrange
        var options = new TokenAcquisitionOptions();
        options.WithIntegratedWindowsAuthentication(Username);

        // Act
        TokenAcquisitionOptions clone = options.Clone();
        clone.WithIntegratedWindowsAuthentication("another@contoso.com");

        // Assert
        Assert.Equal(Username, options.ExtraParameters![Constants.IntegratedWindowsAuthenticationKey]);
        Assert.Equal("another@contoso.com", clone.ExtraParameters![Constants.IntegratedWindowsAuthenticationKey]);
    }

    private static ITokenAcquirer CreateTokenAcquirer(
        MockHttpClientFactory httpFactory,
        string tenant = Tenant,
        string? configurationName = null,
        IMsalTokenCacheProvider? cacheProvider = null,
        IMemoryCache? memoryCache = null)
    {
        TokenAcquirerFactoryTesting.ResetTokenAcquirerFactoryInTest();
        TokenAcquirerFactory factory = TokenAcquirerFactory.GetDefaultInstance();
        factory.Services.Configure<MicrosoftIdentityApplicationOptions>(configurationName ?? string.Empty, options =>
        {
            options.Instance = "https://login.microsoftonline.com/";
            options.TenantId = tenant;
            options.ClientId = "e854a4a7-6c34-449c-b237-fc7a28093d84";
        });
        factory.Services.AddSingleton<IMsalHttpClientFactory>(httpFactory);
        if (cacheProvider is not null)
        {
            factory.Services.AddSingleton(cacheProvider);
        }
        if (memoryCache is not null)
        {
            factory.Services.AddSingleton(memoryCache);
        }

        return factory.Build().GetRequiredService<ITokenAcquirerFactory>().GetTokenAcquirer(configurationName ?? string.Empty);
    }

    private sealed class WindowsAuthenticationHttpClientFactory : MockHttpClientFactory, IMsalWsTrustHttpClientFactory
    {
        public HttpClient GetHttpClient(bool useDefaultCredentials)
        {
            return GetHttpClient();
        }
    }

    private static MockHttpMessageHandler AddFederatedResponses(
        MockHttpClientFactory httpFactory,
        string accountId = TestConstants.Uid,
        string username = Username,
        bool useSaml2 = false)
    {
        httpFactory.AddMockHandler(new MockHttpMessageHandler
        {
            ExpectedMethod = HttpMethod.Get,
            ResponseMessage = MockHttpCreator.CreateSuccessResponseMessage("""
                {
                  "ver": "1.0",
                  "account_type": "Federated",
                  "federation_protocol": "WSTrust",
                  "federation_metadata_url": "https://federation.contoso.com/adfs/services/trust/mex",
                  "cloud_instance_name": "login.microsoftonline.com"
                }
                """),
        });
        httpFactory.AddMockHandler(new MockHttpMessageHandler
        {
            ExpectedMethod = HttpMethod.Get,
            ExpectedUrl = "https://federation.contoso.com/adfs/services/trust/mex",
            ResponseMessage = MockHttpCreator.CreateSuccessResponseMessage("""
                <wsdl:definitions xmlns:wsdl="http://schemas.xmlsoap.org/wsdl/"
                  xmlns:wsp="http://schemas.xmlsoap.org/ws/2004/09/policy"
                  xmlns:wsu="http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd"
                  xmlns:http="http://schemas.microsoft.com/ws/06/2004/policy/http"
                  xmlns:soap12="http://schemas.xmlsoap.org/wsdl/soap12/"
                  xmlns:sp="http://schemas.xmlsoap.org/ws/2005/07/securitypolicy"
                  xmlns:tns="urn:test" xmlns:wsa="http://www.w3.org/2005/08/addressing"
                  targetNamespace="urn:test">
                  <wsp:Policy wsu:Id="WindowsPolicy">
                    <wsp:ExactlyOne><wsp:All>
                      <http:NegotiateAuthentication />
                      <sp:TransportBinding />
                    </wsp:All></wsp:ExactlyOne>
                  </wsp:Policy>
                  <wsdl:binding name="WindowsBinding" type="tns:Trust">
                    <wsp:PolicyReference URI="#WindowsPolicy" />
                    <soap12:binding transport="http://schemas.xmlsoap.org/soap/http" />
                    <wsdl:operation name="Issue">
                      <soap12:operation soapAction="http://docs.oasis-open.org/ws-sx/ws-trust/200512/RST/Issue" />
                    </wsdl:operation>
                  </wsdl:binding>
                  <wsdl:service name="Trust">
                    <wsdl:port name="WindowsPort" binding="tns:WindowsBinding">
                      <soap12:address location="https://federation.contoso.com/adfs/services/trust/13/windowstransport" />
                      <wsa:EndpointReference>
                        <wsa:Address>https://federation.contoso.com/adfs/services/trust/13/windowstransport</wsa:Address>
                      </wsa:EndpointReference>
                    </wsdl:port>
                  </wsdl:service>
                </wsdl:definitions>
                """),
        });
        string tokenType = useSaml2 ? "urn:oasis:names:tc:SAML:2.0:assertion" : "urn:oasis:names:tc:SAML:1.0:assertion";
        string assertion = useSaml2
            ? """
              <saml:Assertion xmlns:saml="urn:oasis:names:tc:SAML:2.0:assertion"
                Version="2.0" ID="test-assertion" IssueInstant="2026-01-01T00:00:00Z">
                <saml:Issuer>urn:test</saml:Issuer>
              </saml:Assertion>
              """
            : """
              <saml:Assertion xmlns:saml="urn:oasis:names:tc:SAML:1.0:assertion"
                MajorVersion="1" MinorVersion="1" AssertionID="test-assertion" Issuer="urn:test" />
              """;
        httpFactory.AddMockHandler(new MockHttpMessageHandler
        {
            ExpectedMethod = HttpMethod.Post,
            ExpectedUrl = FederationEndpoint,
            ResponseMessage = MockHttpCreator.CreateSuccessResponseMessage($$"""
                <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope"
                  xmlns:t="http://docs.oasis-open.org/ws-sx/ws-trust/200512">
                  <s:Body><t:RequestSecurityTokenResponseCollection><t:RequestSecurityTokenResponse>
                    <t:TokenType>{{tokenType}}</t:TokenType>
                    <t:RequestedSecurityToken>
                      {{assertion}}
                    </t:RequestedSecurityToken>
                  </t:RequestSecurityTokenResponse></t:RequestSecurityTokenResponseCollection></s:Body>
                </s:Envelope>
                """),
        });

        string clientInfo = Convert.ToBase64String(Encoding.UTF8.GetBytes(
            $$"""{"uid":"{{accountId}}","utid":"{{Tenant}}"}"""))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return httpFactory.AddMockHandler(new MockHttpMessageHandler
        {
            ExpectedMethod = HttpMethod.Post,
            ResponseMessage = MockHttpCreator.CreateSuccessResponseMessage($$"""
                {
                  "token_type": "Bearer",
                  "expires_in": 3600,
                  "scope": "{{Scope}}",
                  "access_token": "header.payload.signature",
                  "refresh_token": "refresh-token",
                  "client_info": "{{clientInfo}}",
                  "id_token": "{{MockHttpCreator.CreateIdToken(accountId, username, Tenant)}}"
                }
                """),
        });
    }
}
