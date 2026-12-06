// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web.Test.Common;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Microsoft.Identity.Web.Test
{
    /// <summary>
    /// A web API configured with Instance + TenantId on a host that MSAL instance discovery doesn't know calls a
    /// downstream API on behalf of the user. Instance discovery (login.microsoftonline.com) answers invalid_instance
    /// for such a host, so token acquisition only works with DisableInstanceDiscovery.
    /// </summary>
    public class DisableInstanceDiscoveryTests
    {
        private const string TenantId = "test-tenant-id";

        [Fact]
        public async Task OnBehalfOf_DisableInstanceDiscovery_UsesTheTokenEndpointOnlyAsync()
        {
            // Arrange
            var handler = new CapturingHandler();
            using ServiceProvider provider = BuildWebApi("https://idp.contoso.com/", disableInstanceDiscovery: true, handler);
            ClaimsPrincipal user = CreatePrincipalWithBootstrapToken();
            SetCurrentRequest(provider, user);

            // Act
            string accessToken = await provider.GetRequiredService<ITokenAcquisition>().GetAccessTokenForUserAsync(
                ["api://downstream/.default"],
                user: user);

            // Assert
            Assert.Equal("header.payload.signature", accessToken);
            Assert.Equal(["POST https://idp.contoso.com/test-tenant-id/oauth2/v2.0/token"], handler.CapturedRequests);
        }

        [Fact]
        public async Task OnBehalfOf_InstanceDiscoveryEnabled_FailsForAnUnknownHostAsync()
        {
            // Arrange
            var handler = new CapturingHandler();
            using ServiceProvider provider = BuildWebApi("https://idp.fabrikam.com/", disableInstanceDiscovery: false, handler);
            ClaimsPrincipal user = CreatePrincipalWithBootstrapToken();
            SetCurrentRequest(provider, user);

            // Act
            MsalServiceException exception = await Assert.ThrowsAsync<MsalServiceException>(() =>
                provider.GetRequiredService<ITokenAcquisition>().GetAccessTokenForUserAsync(
                    ["api://downstream/.default"],
                    user: user));

            // Assert
            Assert.Equal("invalid_instance", exception.ErrorCode);
            Assert.Contains(handler.CapturedRequests, r => r.StartsWith("GET https://login.microsoftonline.com/common/discovery/instance", StringComparison.Ordinal));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void MergedOptions_DisableInstanceDiscovery_IsMergedFromMicrosoftIdentityOptions(bool value)
        {
            // Arrange
            var mergedOptions = new MergedOptions();

            // Act
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(
                new MicrosoftIdentityOptions { DisableInstanceDiscovery = value },
                mergedOptions);

            // Assert
            Assert.Equal(value, mergedOptions.DisableInstanceDiscovery);
        }

        private static ServiceProvider BuildWebApi(string instance, bool disableInstanceDiscovery, CapturingHandler handler)
        {
            IConfigurationRoot configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AzureAd:Instance"] = instance,
                ["AzureAd:TenantId"] = TenantId,
                ["AzureAd:ClientId"] = "testClientId",
                ["AzureAd:DisableInstanceDiscovery"] = disableInstanceDiscovery ? "true" : "false",
                ["AzureAd:ClientCredentials:0:SourceType"] = "ClientSecret",
                ["AzureAd:ClientCredentials:0:ClientSecret"] = "test-secret",
            }).Build();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IConfiguration>(configuration);
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddMicrosoftIdentityWebApi(configuration.GetSection("AzureAd"))
                .EnableTokenAcquisitionToCallDownstreamApi()
                .AddInMemoryTokenCaches();
            services.AddSingleton<IMsalHttpClientFactory>(new CapturingMsalHttpClientFactory(new HttpClient(handler)));
            ServiceProvider provider = services.BuildServiceProvider();

            // The JWT bearer handler configures its options when a request is authenticated.
            provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
            return provider;
        }

        /// <summary>
        /// Builds a <see cref="ClaimsPrincipal"/> whose identity carries a bootstrap token (an unsecured
        /// JWT string), which IdWeb uses as the user assertion of the on-behalf-of request.
        /// </summary>
        private static ClaimsPrincipal CreatePrincipalWithBootstrapToken()
        {
            string header = Base64UrlEncoder.Encode("{\"alg\":\"none\",\"typ\":\"JWT\"}");
            string payload = Base64UrlEncoder.Encode(
                "{\"aud\":\"testClientId\"," +
                "\"oid\":\"" + TestConstants.Uid + "\"," +
                "\"tid\":\"" + TenantId + "\"," +
                "\"sub\":\"" + TestConstants.Uid + "\"}");
            string bootstrapJwt = header + "." + payload + ".";

            var identity = new CaseSensitiveClaimsIdentity(
                [
                    new Claim("oid", TestConstants.Uid),
                    new Claim("tid", TenantId),
                ],
                authenticationType: "Bearer")
            {
                BootstrapContext = bootstrapJwt,
            };

            return new ClaimsPrincipal(identity);
        }

        // The web API's current request, authenticated as the user.
        private static void SetCurrentRequest(ServiceProvider provider, ClaimsPrincipal user)
        {
            var httpContext = new DefaultHttpContext { User = user };
            httpContext.Request.Scheme = "https";
            httpContext.Request.Host = new HostString("api.contoso.com");
            provider.GetRequiredService<IHttpContextAccessor>().HttpContext = httpContext;
        }

        private class CapturingMsalHttpClientFactory : IMsalHttpClientFactory
        {
            private readonly HttpClient _httpClient;
            public CapturingMsalHttpClientFactory(HttpClient httpClient) => _httpClient = httpClient;
            public HttpClient GetHttpClient() => _httpClient;
        }

        /// <summary>
        /// Captures every request MSAL sends. Instance discovery answers like login.microsoftonline.com does for an
        /// unknown host; any other request gets a token.
        /// </summary>
        private class CapturingHandler : HttpMessageHandler
        {
            public List<string> CapturedRequests { get; } = [];

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string url = request.RequestUri!.GetLeftPart(UriPartial.Path);
                lock (CapturedRequests)
                {
                    CapturedRequests.Add($"{request.Method} {url}");
                }

                return Task.FromResult(url.EndsWith("/discovery/instance", StringComparison.Ordinal)
                    ? new HttpResponseMessage(HttpStatusCode.BadRequest)
                    {
                        Content = new StringContent("{\"error\":\"invalid_instance\",\"error_description\":\"AADSTS50049: Unknown or invalid instance.\"}"),
                    }
                    : new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"token_type\":\"Bearer\",\"expires_in\":3599,\"access_token\":\"header.payload.signature\"}"),
                    });
            }
        }
    }
}
