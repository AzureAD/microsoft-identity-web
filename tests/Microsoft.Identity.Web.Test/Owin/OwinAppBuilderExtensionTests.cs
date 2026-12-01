// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Security.Authentication;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Identity.Web.OWIN;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Owin;
using Microsoft.Owin.Security.Notifications;
using Microsoft.Owin.Security.OpenIdConnect;
using NSubstitute;
using Owin;
using Xunit;

namespace Microsoft.Identity.Web.Test.Owin
{
    /// <summary>
    /// Tests for the OWIN web app sign-in adapter, covering the home account identifier (uid/utid)
    /// handling that is sourced from the token that was actually redeemed. Both the no-session
    /// (OWIN context) and session storage branches are exercised.
    /// </summary>
    public class OwinAppBuilderExtensionTests
    {
        private const string HomeObjectId = "home-object-id";
        private const string HomeTenantId = "home-tenant-id";

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task WebApp_RejectsSigningKeyFromAnotherTenant(bool useStaticConfiguration)
        {
            // Arrange
            const string clientId = "11111111-1111-1111-1111-111111111111";
            const string keyTenant = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
            const string otherTenant = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";
            const string instance = "https://login.microsoftonline.com/";
            using var rsa = RSA.Create();
            rsa.KeySize = 2048;
            var key = new RsaSecurityKey(rsa) { KeyId = "tenant-key" };
            var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(key);
            jwk.AdditionalData["issuer"] = $"{instance}{keyTenant}/v2.0";
            var configuration = new OpenIdConnectConfiguration
            {
                Issuer = instance + "{tenantid}/v2.0",
                JsonWebKeySet = new JsonWebKeySet(),
            };
            configuration.JsonWebKeySet.Keys.Add(jwk);
            configuration.SigningKeys.Add(jwk);
            IConfigurationManager<OpenIdConnectConfiguration> manager = useStaticConfiguration
                ? new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration)
                : new ConfigurationManager<OpenIdConnectConfiguration>(
                    instance + "organizations/v2.0/.well-known/openid-configuration",
                    new TestConfigurationRetriever(configuration));
            var app = Substitute.For<IAppBuilder>();
            OpenIdConnectAuthenticationOptions? options = null;
            bool existingHandlerCalled = false;
            app.AddMicrosoftIdentityWebApp(new TestOwinFactory(clientId), updateOptions: configured =>
            {
                options = configured;
                configured.ConfigurationManager = manager;
                configured.Notifications.MessageReceived = _ =>
                {
                    existingHandlerCalled = true;
                    return Task.CompletedTask;
                };
            });
            Assert.NotNull(options);

            // Act
            await options.Notifications.MessageReceived(
                new MessageReceivedNotification<OpenIdConnectMessage, OpenIdConnectAuthenticationOptions>(
                    new OwinContext(), options));
            var parameters = options.TokenValidationParameters.Clone();
            parameters.ValidAudience = clientId;
            parameters.ValidIssuer = configuration.Issuer;
            parameters.IssuerSigningKey = jwk;
            var handler = new JsonWebTokenHandler();
            string Token(string tenant) => handler.CreateToken(new SecurityTokenDescriptor
            {
                Issuer = $"{instance}{tenant}/v2.0",
                Audience = clientId,
                Expires = DateTime.UtcNow.AddMinutes(5),
                Claims = new Dictionary<string, object> { ["tid"] = tenant, ["ver"] = "2.0" },
                SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
            });

            // Assert
            Assert.True(existingHandlerCalled);
            Assert.NotNull(parameters.ConfigurationManager);
            var exception = Assert.ThrowsAny<SecurityTokenException>(() =>
                options.SecurityTokenValidator.ValidateToken(Token(otherTenant), parameters, out _));
            Assert.Contains("IDX40005", exception.Message, StringComparison.Ordinal);
            var principal = options.SecurityTokenValidator.ValidateToken(Token(keyTenant), parameters, out _);
            Assert.NotNull(principal.Identity);
            Assert.True(principal.Identity.IsAuthenticated);
        }

        private sealed class TestOwinFactory : OwinTokenAcquirerFactory
        {
            public TestOwinFactory(string clientId)
            {
                Configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AzureAd:Instance"] = "https://login.microsoftonline.com/",
                    ["AzureAd:TenantId"] = "organizations",
                    ["AzureAd:ClientId"] = clientId,
                }).Build();
            }
        }

        private sealed class TestConfigurationRetriever : IConfigurationRetriever<OpenIdConnectConfiguration>
        {
            private readonly OpenIdConnectConfiguration _configuration;

            public TestConfigurationRetriever(OpenIdConnectConfiguration configuration) => _configuration = configuration;

            public Task<OpenIdConnectConfiguration> GetConfigurationAsync(
                string address, IDocumentRetriever retriever, CancellationToken cancellationToken)
                => Task.FromResult(_configuration);
        }

        [Fact]
        public void HomeAccountIdentifier_NoSession_StampsRedeemedValuesOnIdentity()
        {
            var owinContext = new OwinContext();
            var httpContext = Substitute.For<HttpContextBase>();
            httpContext.Session.Returns((HttpSessionStateBase)null!);
            var identity = new CaseSensitiveClaimsIdentity();

            // AuthorizationCodeReceived stashes the redeemed token's home account id, and
            // SecurityTokenValidated reads it back and stamps the account-identifier claims.
            AppBuilderExtension.StoreHomeAccountIdentifier(owinContext, httpContext, HomeObjectId, HomeTenantId);
            (string? homeObjectId, string? homeTenantId) = AppBuilderExtension.GetAndRemoveHomeAccountIdentifier(owinContext, httpContext);
            AppBuilderExtension.AddHomeAccountIdentifierClaims(identity, homeObjectId, homeTenantId);

            Assert.Equal(HomeObjectId, identity.FindFirst(ClaimConstants.UniqueObjectIdentifier)?.Value);
            Assert.Equal(HomeTenantId, identity.FindFirst(ClaimConstants.UniqueTenantIdentifier)?.Value);
        }

        [Fact]
        public void HomeAccountIdentifier_WithSession_StampsRedeemedValuesOnIdentity()
        {
            var owinContext = new OwinContext();
            var session = new FakeHttpSessionState();
            var httpContext = Substitute.For<HttpContextBase>();
            httpContext.Session.Returns(session);
            var identity = new CaseSensitiveClaimsIdentity();

            AppBuilderExtension.StoreHomeAccountIdentifier(owinContext, httpContext, HomeObjectId, HomeTenantId);
            (string? homeObjectId, string? homeTenantId) = AppBuilderExtension.GetAndRemoveHomeAccountIdentifier(owinContext, httpContext);
            AppBuilderExtension.AddHomeAccountIdentifierClaims(identity, homeObjectId, homeTenantId);

            Assert.Equal(HomeObjectId, identity.FindFirst(ClaimConstants.UniqueObjectIdentifier)?.Value);
            Assert.Equal(HomeTenantId, identity.FindFirst(ClaimConstants.UniqueTenantIdentifier)?.Value);
        }

        [Fact]
        public void GetAndRemoveHomeAccountIdentifier_NoSession_RemovesValuesAfterRead()
        {
            var owinContext = new OwinContext();
            var httpContext = Substitute.For<HttpContextBase>();
            httpContext.Session.Returns((HttpSessionStateBase)null!);

            AppBuilderExtension.StoreHomeAccountIdentifier(owinContext, httpContext, HomeObjectId, HomeTenantId);
            AppBuilderExtension.GetAndRemoveHomeAccountIdentifier(owinContext, httpContext);

            (string? homeObjectId, string? homeTenantId) = AppBuilderExtension.GetAndRemoveHomeAccountIdentifier(owinContext, httpContext);

            Assert.Null(homeObjectId);
            Assert.Null(homeTenantId);
        }

        [Fact]
        public void GetAndRemoveHomeAccountIdentifier_WithSession_RemovesValuesAfterRead()
        {
            var owinContext = new OwinContext();
            var session = new FakeHttpSessionState();
            var httpContext = Substitute.For<HttpContextBase>();
            httpContext.Session.Returns(session);

            AppBuilderExtension.StoreHomeAccountIdentifier(owinContext, httpContext, HomeObjectId, HomeTenantId);
            AppBuilderExtension.GetAndRemoveHomeAccountIdentifier(owinContext, httpContext);

            (string? homeObjectId, string? homeTenantId) = AppBuilderExtension.GetAndRemoveHomeAccountIdentifier(owinContext, httpContext);

            Assert.Null(homeObjectId);
            Assert.Null(homeTenantId);
        }

        [Fact]
        public void StoreHomeAccountIdentifier_WithMissingValue_StoresNothing()
        {
            var owinContext = new OwinContext();
            var httpContext = Substitute.For<HttpContextBase>();
            httpContext.Session.Returns((HttpSessionStateBase)null!);

            AppBuilderExtension.StoreHomeAccountIdentifier(owinContext, httpContext, HomeObjectId, homeTenantId: null);

            (string? homeObjectId, string? homeTenantId) = AppBuilderExtension.GetAndRemoveHomeAccountIdentifier(owinContext, httpContext);

            Assert.Null(homeObjectId);
            Assert.Null(homeTenantId);
        }

        [Fact]
        public void AddHomeAccountIdentifierClaims_B2CHomeObjectId_StampsClaims()
        {
            var identity = new CaseSensitiveClaimsIdentity();
            string b2cHomeObjectId = $"{HomeObjectId}-b2c_1_susi";

            AppBuilderExtension.AddHomeAccountIdentifierClaims(identity, b2cHomeObjectId, HomeTenantId);

            Assert.Equal(b2cHomeObjectId, identity.FindFirst(ClaimConstants.UniqueObjectIdentifier)?.Value);
            Assert.Equal(HomeTenantId, identity.FindFirst(ClaimConstants.UniqueTenantIdentifier)?.Value);
        }

        [Fact]
        public void AddHomeAccountIdentifierClaims_NullValues_AddsNothing()
        {
            var identity = new CaseSensitiveClaimsIdentity();

            AppBuilderExtension.AddHomeAccountIdentifierClaims(identity, homeObjectId: null, homeTenantId: null);

            Assert.False(identity.HasClaim(c => c.Type == ClaimConstants.UniqueObjectIdentifier));
            Assert.False(identity.HasClaim(c => c.Type == ClaimConstants.UniqueTenantIdentifier));
        }

        [Fact]
        public void AddHomeAccountIdentifierClaims_ConflictingInjectedObjectIdClaim_Throws()
        {
            var identity = new CaseSensitiveClaimsIdentity(new[] { new Claim(ClaimConstants.UniqueObjectIdentifier, "app-injected-uid") });

            Assert.Throws<AuthenticationException>(() =>
                AppBuilderExtension.AddHomeAccountIdentifierClaims(identity, HomeObjectId, HomeTenantId));
        }

        [Fact]
        public void AddHomeAccountIdentifierClaims_ConflictingInjectedTenantIdClaim_Throws()
        {
            var identity = new CaseSensitiveClaimsIdentity(new[] { new Claim(ClaimConstants.UniqueTenantIdentifier, "app-injected-utid") });

            Assert.Throws<AuthenticationException>(() =>
                AppBuilderExtension.AddHomeAccountIdentifierClaims(identity, HomeObjectId, HomeTenantId));
        }

        private sealed class FakeHttpSessionState : HttpSessionStateBase
        {
            private readonly Dictionary<string, object> _store = new Dictionary<string, object>();

            public override object this[string name]
            {
                get => _store.TryGetValue(name, out var value) ? value : null!;
                set => _store[name] = value;
            }

            public override void Add(string name, object value) => _store[name] = value;

            public override void Remove(string name) => _store.Remove(name);
        }
    }
}
