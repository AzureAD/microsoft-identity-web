// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web.Test.Common;
using Microsoft.Identity.Web.Extensibility;
using NSubstitute;
using Xunit;

namespace Microsoft.Identity.Web.Test
{
    [Collection(nameof(TokenAcquirerFactorySingletonProtection))]
    public class BaseAuthorizationHeaderProviderTest
    {
        public BaseAuthorizationHeaderProviderTest()
        {
            TokenAcquirerFactory.ResetDefaultInstance(); // Test only
        }

        [Fact]
        public async Task MessageHandler_LegacyOverrideReadsPerRequestScopesFromHandlerOptions()
        {
            var services = new ServiceCollection();
            services.AddSingleton(Substitute.For<ITokenAcquisition>());
            using var serviceProvider = services.BuildServiceProvider();
            var provider = new HandlerScopesAuthorizationHeaderProvider(serviceProvider);
            using var client = new HttpClient(new MicrosoftIdentityMessageHandler(provider, new MicrosoftIdentityMessageHandlerOptions
            {
                ProtocolScheme = "Custom",
                Scopes = { "default" },
            })
            {
                InnerHandler = new ProviderTestHandler("Custom first+second"),
            });
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/")
                .WithAuthenticationOptions(new MicrosoftIdentityMessageHandlerOptions
                {
                    ProtocolScheme = "Custom",
                    Scopes = { "first", "second" },
                });

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task Consumers_PreserveInheritedLegacyOverride_AndPreferExplicitRichOverride(bool useMessageHandler, bool overrideRich)
        {
            // Arrange
            var services = new ServiceCollection();
            services.AddSingleton(Substitute.For<ITokenAcquisition>());
            using var serviceProvider = services.BuildServiceProvider();
            BaseAuthorizationHeaderProvider provider = overrideRich
                ? new RichAuthorizationHeaderProvider(serviceProvider)
                : new InheritedLegacyAuthorizationHeaderProvider(serviceProvider);
            string expectedHeader = overrideRich ? "Custom rich" : "Custom legacy";
            using var transport = new ProviderTestHandler(expectedHeader);
            using var transportClient = new HttpClient(transport);
            var httpFactory = Substitute.For<IHttpClientFactory>();
            httpFactory.CreateClient(Arg.Any<string>()).Returns(transportClient);

            // Act
            if (useMessageHandler)
            {
                using var handler = new MicrosoftIdentityMessageHandler(provider, new MicrosoftIdentityMessageHandlerOptions
                {
                    ProtocolScheme = "Custom",
                    Scopes = { "scope" },
                })
                {
                    InnerHandler = new ProviderTestHandler(expectedHeader),
                };
                using var client = new HttpClient(handler);
                using var response = await client.GetAsync("https://api.example.com/");
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
            else
            {
                var api = new DownstreamApi(provider, Substitute.For<IOptionsMonitor<DownstreamApiOptions>>(),
                    httpFactory, Microsoft.Extensions.Logging.Abstractions.NullLogger<DownstreamApi>.Instance);
                using var response = await api.CallApiAsync(new DownstreamApiOptions
                {
                    BaseUrl = "https://api.example.com/",
                    ProtocolScheme = "Custom",
                    Scopes = new[] { "scope" },
                });
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RichNativeTokenBinding_PreservesDefaultBindingCertificate(bool overrideLegacy)
        {
            // Arrange
            var tokenAcquisition = Substitute.For<ITokenAcquisition>();
            var authenticationResult = new AuthenticationResult(
                "native-token", false, null, DateTimeOffset.UtcNow.AddHours(1), DateTimeOffset.UtcNow.AddHours(1),
                null, null, null, new[] { "scope" }, Guid.NewGuid());
            byte[] certificateBytes = Convert.FromBase64String(TestConstants.CertificateX5c);
#if NET9_0_OR_GREATER
            using var certificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificate(certificateBytes);
#else
            using var certificate = new System.Security.Cryptography.X509Certificates.X509Certificate2(certificateBytes);
#endif
            authenticationResult.BindingCertificate = certificate;
            tokenAcquisition.GetAuthenticationResultForAppAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TokenAcquisitionOptions>())
                .Returns(authenticationResult);
            var services = new ServiceCollection();
            services.AddSingleton(tokenAcquisition);
            using var serviceProvider = services.BuildServiceProvider();
            BaseAuthorizationHeaderProvider provider = overrideLegacy
                ? new InheritedLegacyAuthorizationHeaderProvider(serviceProvider)
                : new BaseAuthorizationHeaderProvider(serviceProvider);

            // Act
            var result = await provider.CreateAuthorizationHeaderInformationAsync(new[] { "scope" },
                new AuthorizationHeaderProviderOptions { ProtocolScheme = "mtls_pop", RequestAppToken = true });

            // Assert
            Assert.True(result.Succeeded);
            Assert.Same(certificate, result.Result!.BindingCertificate);
            Assert.Contains("native-token", result.Result.AuthorizationHeaderValue, StringComparison.Ordinal);
        }

        private sealed class HandlerScopesAuthorizationHeaderProvider(IServiceProvider services) : BaseAuthorizationHeaderProvider(services)
        {
            public override Task<string> CreateAuthorizationHeaderAsync(
                IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? options = null,
                ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
            {
                var handlerOptions = (MicrosoftIdentityMessageHandlerOptions)options!;
                return Task.FromResult("Custom " + string.Join("+", handlerOptions.Scopes));
            }
        }

        private class LegacyAuthorizationHeaderProvider : BaseAuthorizationHeaderProvider
        {
            public LegacyAuthorizationHeaderProvider(IServiceProvider services) : base(services)
            {
            }

            public override Task<string> CreateAuthorizationHeaderAsync(
                IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? options = null,
                ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
                => Task.FromResult("Custom legacy");
        }

        private class InheritedLegacyAuthorizationHeaderProvider : LegacyAuthorizationHeaderProvider
        {
            public InheritedLegacyAuthorizationHeaderProvider(IServiceProvider services) : base(services)
            {
            }
        }

        private sealed class RichAuthorizationHeaderProvider : InheritedLegacyAuthorizationHeaderProvider
        {
            public RichAuthorizationHeaderProvider(IServiceProvider services) : base(services)
            {
            }

            public override Task<OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>> CreateAuthorizationHeaderInformationAsync(
                IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? options = null,
                ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
                => Task.FromResult(new OperationResult<AuthorizationHeaderInformation, AuthorizationHeaderError>(
                    new AuthorizationHeaderInformation { AuthorizationHeaderValue = "Custom rich" }));
        }

        private sealed class ProviderTestHandler(string expectedHeader) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Assert.Equal(expectedHeader, request.Headers.Authorization?.ToString());
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
        }

        // Example of extension
        class CustomAuthorizationHeaderProvider : BaseAuthorizationHeaderProvider
        {
            public CustomAuthorizationHeaderProvider(IServiceProvider serviceProvider) : base(serviceProvider)
            {
            }
            public override Task<string> CreateAuthorizationHeaderForAppAsync(string scopes, AuthorizationHeaderProviderOptions? downstreamApiOptions = null, CancellationToken cancellationToken = default)
            {
                if (downstreamApiOptions?.ProtocolScheme == "Custom")
                    return Task.FromResult("CustomHeaderForApp");
                else
                    return base.CreateAuthorizationHeaderForAppAsync(scopes, downstreamApiOptions, cancellationToken);
            }

            public override Task<string> CreateAuthorizationHeaderForUserAsync(IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null, ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
            {
                if (authorizationHeaderProviderOptions?.ProtocolScheme == "Custom")
                    return Task.FromResult("CustomHeaderForUser");
                else
                    return base.CreateAuthorizationHeaderForUserAsync(scopes, authorizationHeaderProviderOptions, claimsPrincipal, cancellationToken);
            }

            public override Task<string> CreateAuthorizationHeaderAsync(IEnumerable<string> scopes, AuthorizationHeaderProviderOptions? authorizationHeaderProviderOptions = null, ClaimsPrincipal? claimsPrincipal = null, CancellationToken cancellationToken = default)
            {
                if (claimsPrincipal == null && authorizationHeaderProviderOptions?.ProtocolScheme == "Custom")
                    return Task.FromResult("CustomHeaderForApp");
                else if (claimsPrincipal != null && authorizationHeaderProviderOptions?.ProtocolScheme == "Custom")
                    return Task.FromResult("CustomHeaderForUser");
                else
                    return base.CreateAuthorizationHeaderAsync(scopes, authorizationHeaderProviderOptions, claimsPrincipal, cancellationToken);
            }
        }

        // Mock for ITokenAcquisition
        class CustomTokenAcquisition : ITokenAcquisition
        {
            public Task<string> GetAccessTokenForAppAsync(string scope, string? authenticationScheme, string? tenant = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null)
            {
                throw new NotImplementedException();
            }

            public Task<string> GetAccessTokenForUserAsync(IEnumerable<string> scopes, string? authenticationScheme, string? tenantId = null, string? userFlow = null, ClaimsPrincipal? user = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null)
            {
                throw new NotImplementedException();
            }

            public Task<AuthenticationResult> GetAuthenticationResultForAppAsync(string scopes, string? authenticationOptionsName = null, string? tenant = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null, CancellationToken cancellationToken = default)
            {
                throw new NotImplementedException();
            }

            public Task<AuthenticationResult> GetAuthenticationResultForAppAsync(string scope, string? authenticationScheme, string? tenant = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null)
            {
                throw new NotImplementedException();
            }

            public Task<AuthenticationResult> GetAuthenticationResultForUserAsync(IEnumerable<string> scopes, string? authenticationOptionsName = null, string? tenant = null, string? userFlow = null, ClaimsPrincipal? claimsPrincipal = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null, CancellationToken cancellationToken = default)
            {
                throw new NotImplementedException();
            }

            public Task<AuthenticationResult> GetAuthenticationResultForUserAsync(IEnumerable<string> scopes, string? authenticationScheme, string? tenantId = null, string? userFlow = null, ClaimsPrincipal? user = null, TokenAcquisitionOptions? tokenAcquisitionOptions = null)
            {
                return Task.FromResult(new AuthenticationResult("eXY", false, null, DateTimeOffset.Now, DateTimeOffset.Now, null, null, null, null, Guid.Empty));
            }

            public string GetEffectiveAuthenticationScheme(string? authenticationScheme)
            {
                throw new NotImplementedException();
            }

            public void ReplyForbiddenWithWwwAuthenticateHeader(IEnumerable<string> scopes, MsalUiRequiredException msalServiceException, string? authenticationScheme, HttpResponse? httpResponse = null)
            {
                throw new NotImplementedException();
            }

            public Task ReplyForbiddenWithWwwAuthenticateHeaderAsync(IEnumerable<string> scopes, MsalUiRequiredException msalServiceException, HttpResponse? httpResponse = null)
            {
                throw new NotImplementedException();
            }
        }

        [Fact]
        public async Task TestBaseAuthorizationHeaderProviderAsync()
        {
            TokenAcquirerFactory.ResetDefaultInstance();
            TokenAcquirerFactory tokenAcquirerFactory = TokenAcquirerFactory.GetDefaultInstance();
            // Test the extensibility
            tokenAcquirerFactory.Services.AddSingleton<IAuthorizationHeaderProvider, CustomAuthorizationHeaderProvider>();

            // Mock the token acquisition
            tokenAcquirerFactory.Services.AddSingleton<ITokenAcquisition, CustomTokenAcquisition>();
            var serviceProvider = tokenAcquirerFactory.Build();

            IAuthorizationHeaderProvider authorizationHeaderProvider = serviceProvider.GetRequiredService<IAuthorizationHeaderProvider>();
            
            // test acquiring a header on behalf of a user
            string result = await authorizationHeaderProvider.CreateAuthorizationHeaderForUserAsync(["scope"],
                new AuthorizationHeaderProviderOptions { ProtocolScheme = "Custom" }, new ClaimsPrincipal(), CancellationToken.None);
            Assert.Equal("CustomHeaderForUser", result);

            result = await authorizationHeaderProvider.CreateAuthorizationHeaderForUserAsync(["scope"],
                new AuthorizationHeaderProviderOptions { }, new ClaimsPrincipal(), CancellationToken.None);
            Assert.Equal("Bearer eXY", result);

            result = await authorizationHeaderProvider.CreateAuthorizationHeaderAsync(["scope"],
                new AuthorizationHeaderProviderOptions { ProtocolScheme = "Custom" }, new ClaimsPrincipal(), CancellationToken.None);
            Assert.Equal("CustomHeaderForUser", result);

            TokenAcquirerFactory.ResetDefaultInstance(); // Test only

            // test acquiring a header on behalf of an app
            result = await authorizationHeaderProvider.CreateAuthorizationHeaderForAppAsync("scope",
                new AuthorizationHeaderProviderOptions { ProtocolScheme = "Custom" }, CancellationToken.None);
            Assert.Equal("CustomHeaderForApp", result);

            result = await authorizationHeaderProvider.CreateAuthorizationHeaderAsync(["scope"],
                new AuthorizationHeaderProviderOptions { ProtocolScheme = "Custom" }, null, CancellationToken.None);
            Assert.Equal("CustomHeaderForApp", result);

            TokenAcquirerFactory.ResetDefaultInstance(); // Test only
        }
    }
}
