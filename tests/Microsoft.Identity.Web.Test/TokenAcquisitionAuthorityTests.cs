// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensibility;
using Microsoft.Identity.Web.Test.Common.Mocks;
using Microsoft.Identity.Web.Test.Common.TestHelpers;
using Microsoft.Identity.Web.TokenCacheProviders.InMemory;
using NSubstitute;
using Xunit;
using TC = Microsoft.Identity.Web.Test.Common.TestConstants;

namespace Microsoft.Identity.Web.Test
{
    public class TokenAcquisitionAuthorityTests
    {
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
        private TokenAcquisition _tokenAcquisition;
        private TokenAcquisitionAspnetCoreHost _tokenAcquisitionAspnetCoreHost;
        private ServiceProvider _provider;
        private IOptionsMonitor<ConfidentialClientApplicationOptions> _applicationOptionsMonitor;
        private IOptionsMonitor<MicrosoftIdentityOptions> _microsoftIdentityOptionsMonitor;
        private ICredentialsLoader _credentialsLoader;
        private Func<ExecutionResult, Task>? _backgroundRefreshCallback;
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.

        private void InitializeTokenAcquisitionObjects()
        {
            _credentialsLoader = new DefaultCredentialsLoader();
            _tokenAcquisitionAspnetCoreHost = new TokenAcquisitionAspnetCoreHost(
                MockHttpContextAccessor.CreateMockHttpContextAccessor(),
                _provider.GetRequiredService<IMergedOptionsStore>(),
                _provider);
            _tokenAcquisition = new TokenAcquisitionAspNetCore(
                new MsalTestTokenCacheProvider(
                _provider.GetRequiredService<IMemoryCache>(),
                _provider.GetRequiredService<IOptions<MsalMemoryTokenCacheOptions>>()),
                _provider.GetRequiredService<IHttpClientFactory>(),
                _provider.GetRequiredService<ILogger<TokenAcquisition>>(),
                _tokenAcquisitionAspnetCoreHost,
                _provider);
        }

        private void BuildTheRequiredServices()
        {
            var services = new ServiceCollection();
            services.AddTransient(
                provider => _microsoftIdentityOptionsMonitor);
            services.AddTransient(
                provider => _applicationOptionsMonitor);
            services.Configure<MergedOptions>(options => { });
            services.Configure<TokenAcquisitionExtensionOptions>(
                options => options.OnBackgroundTokenRefreshCompleted = _backgroundRefreshCallback);
            services.AddHttpClient();
            services.AddInMemoryTokenCaches();
            services.AddTokenAcquisition();
            services.AddLogging();
            services.AddAuthentication();
            _provider = services.BuildServiceProvider();
        }

        [Theory]
        [InlineData(JwtBearerDefaults.AuthenticationScheme)]
        [InlineData(OpenIdConnectDefaults.AuthenticationScheme)]
#pragma warning disable xUnit1012 // Null should only be used for nullable parameters
        [InlineData(null)]
#pragma warning restore xUnit1012 // Null should only be used for nullable parameters
        public void VerifyCorrectSchemeTests(string scheme)
        {
            BuildTheRequiredServices();
            InitializeTokenAcquisitionObjects();

            if (!string.IsNullOrEmpty(scheme))
            {
                Assert.Equal(scheme, _tokenAcquisition.GetEffectiveAuthenticationScheme(scheme));
            }
            else
            {
                Assert.Equal(OpenIdConnectDefaults.AuthenticationScheme, _tokenAcquisition.GetEffectiveAuthenticationScheme(scheme));
            }
        }

        [Theory]
        [InlineData(TC.B2CInstance)]
        [InlineData(TC.B2CLoginMicrosoft)]
        [InlineData(TC.B2CInstance, true)]
        [InlineData(TC.B2CLoginMicrosoft, true)]
        public async Task VerifyCorrectAuthorityUsedInTokenAcquisition_B2CAuthorityTestsAsync(
            string authorityInstance,
            bool withTfp = false)
        {
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                SignUpSignInPolicyId = TC.B2CSignUpSignInUserFlow,
                Domain = TC.B2CTenant,
            });

            if (withTfp)
            {
                _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
                {
                    Instance = authorityInstance + "/tfp/",
                    ClientId = TC.ConfidentialClientId,
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                    ClientSecret = TC.ClientSecret,
#pragma warning restore CS0618
                });
            }
            else
            {
                _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
                {
                    Instance = authorityInstance,
                    ClientId = TC.ConfidentialClientId,
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                    ClientSecret = TC.ClientSecret,
#pragma warning restore CS0618
                });
            }

            BuildTheRequiredServices();
            MergedOptions mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);

            InitializeTokenAcquisitionObjects();

            IConfidentialClientApplication app = await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, isTokenBinding: false);

            string expectedAuthority = string.Format(
                CultureInfo.InvariantCulture,
                "{0}/tfp/{1}/{2}/",
                authorityInstance,
                TC.B2CTenant,
                TC.B2CSignUpSignInUserFlow);

            Assert.Equal(expectedAuthority, app.Authority);
        }

        [Theory]
        [InlineData("https://localhost:1234")]
        [InlineData("")]
        public async Task VerifyCorrectRedirectUriAsync(
            string redirectUri)
        {
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                Authority = TC.AuthorityCommonTenant,
                ClientId = TC.ConfidentialClientId,
                CallbackPath = string.Empty,
            });

            _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
            {
                Instance = TC.AadInstance,
                RedirectUri = redirectUri,
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                ClientSecret = TC.ClientSecret,
#pragma warning restore CS0618
            });

            BuildTheRequiredServices();
            MergedOptions mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);

            InitializeTokenAcquisitionObjects();

            IConfidentialClientApplication app = await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, isTokenBinding: false);

            if (!string.IsNullOrEmpty(redirectUri))
            {
                Assert.Equal(redirectUri, app.AppConfig.RedirectUri);
            }
            else
            {
                Assert.Equal("https://IdentityDotNetSDKAutomation/", app.AppConfig.RedirectUri);
            }
        }

        [Fact]
        public async Task GetOrBuildConfidentialClientApplication_WithBackgroundRefreshCallback_BuildsApp()
        {
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                Authority = TC.AuthorityCommonTenant,
                ClientId = TC.ConfidentialClientId,
                CallbackPath = string.Empty,
            });

            _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
            {
                Instance = TC.AadInstance,
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                ClientSecret = TC.ClientSecret,
#pragma warning restore CS0618
            });

            // Configure the background (proactive) token-refresh completion callback. The CCA build path
            // must apply it via the experimental OnBackgroundTokenRefreshCompleted extension without MSAL throwing.
            _backgroundRefreshCallback = _ => Task.CompletedTask;

            BuildTheRequiredServices();
            MergedOptions mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);

            InitializeTokenAcquisitionObjects();

            IConfidentialClientApplication app = await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, isTokenBinding: false);

            Assert.NotNull(app);
        }

        [Fact]
        public async Task VerifyDifferentRegionsDifferentAppAsync()
        {
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                Authority = TC.AuthorityCommonTenant,
                ClientId = TC.ConfidentialClientId,
                CallbackPath = string.Empty,
            });

            _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
            {
                Instance = TC.AadInstance,
                RedirectUri = "http://localhost:1729/",
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                ClientSecret = TC.ClientSecret,
#pragma warning restore CS0618
            });

            BuildTheRequiredServices();
            MergedOptions mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);

            InitializeTokenAcquisitionObjects();

            mergedOptions.AzureRegion = "UKEast";

            IConfidentialClientApplication appEast = await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, isTokenBinding: false);

            mergedOptions.AzureRegion = "UKWest";

            IConfidentialClientApplication appWest = await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, isTokenBinding: false);

            Assert.NotSame(appEast, appWest);
        }

        /// <summary>
        /// Proves that the CCA cache key includes isTokenBinding, ensuring a bearer-cached
        /// CCA is never reused for an mTLS PoP request.
        ///
        /// When isTokenBinding=true with a secret credential, BuildConfidentialClientApplication
        /// correctly throws IDW10115 (secret can't do mTLS binding). The important thing this
        /// test verifies is that the PoP call does NOT silently return the cached bearer CCA —
        /// it attempts a fresh build (and fails for a valid reason: wrong credential type).
        ///
        /// Before the cache-key fix, the second call would return the bearer CCA unchanged
        /// (no throw), and MSAL would later throw at request time with the confusing error:
        /// "A string-returning client assertion callback cannot be used over mTLS."
        /// </summary>
        [Fact]
        public async Task GetOrBuildCca_BearerThenTokenBinding_DoesNotReturnCachedBearerApp()
        {
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                Authority = TC.AuthorityCommonTenant,
                ClientId = TC.ConfidentialClientId,
                CallbackPath = string.Empty,
            });

            _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
            {
                Instance = TC.AadInstance,
                RedirectUri = "http://localhost:1729/",
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                ClientSecret = TC.ClientSecret,
#pragma warning restore CS0618
            });

            BuildTheRequiredServices();
            MergedOptions mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);

            InitializeTokenAcquisitionObjects();

            // First call: bearer (isTokenBinding=false) — caches a CCA with secret credential.
            IConfidentialClientApplication bearerApp = await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, isTokenBinding: false);
            Assert.NotNull(bearerApp);

            // Second call: PoP (isTokenBinding=true) — with the fix, uses a different cache key,
            // so it attempts a fresh build. A secret credential can't do token binding, so
            // BuildConfidentialClientApplication correctly throws IDW10115.
            // Before the fix, this would silently return bearerApp (wrong behavior).
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, isTokenBinding: true));

            Assert.Contains("IDW10115", ex.Message, StringComparison.Ordinal);
        }

        /// <summary>
        /// Reverse direction of the bearer→PoP test: proves that a PoP-cached CCA
        /// (isTokenBinding=true) is not reused for a subsequent bearer call
        /// (isTokenBinding=false). With a secret credential, the PoP build throws
        /// IDW10115 (expected), and the bearer build succeeds independently.
        /// </summary>
        [Fact]
        public async Task GetOrBuildCca_TokenBindingThenBearer_DoesNotReturnCachedPopApp()
        {
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                Authority = TC.AuthorityCommonTenant,
                ClientId = TC.ConfidentialClientId,
                CallbackPath = string.Empty,
            });

            _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
            {
                Instance = TC.AadInstance,
                RedirectUri = "http://localhost:1729/",
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                ClientSecret = TC.ClientSecret,
#pragma warning restore CS0618
            });

            BuildTheRequiredServices();
            MergedOptions mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);

            InitializeTokenAcquisitionObjects();

            // First call: PoP (isTokenBinding=true) — secret can't do token binding, so
            // BuildConfidentialClientApplication correctly throws IDW10115.
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, isTokenBinding: true));

            // Second call: bearer (isTokenBinding=false) — must succeed independently.
            // Before the fix, the failed PoP build would not have cached anything (it threw),
            // but a successful PoP build WOULD have cached under the same key as bearer,
            // causing the bearer call to reuse the wrong CCA.
            IConfidentialClientApplication bearerApp = await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, isTokenBinding: false);
            Assert.NotNull(bearerApp);

            // Verify bearer CCA is cached and reusable with its own key.
            IConfidentialClientApplication bearerApp2 = await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, isTokenBinding: false);
            Assert.Same(bearerApp, bearerApp2);
        }

        #region CCA cache-key regression tests

        private static MergedOptions CreateOptionsWithOidcSignedAssertion(bool useBoundCredential)
        {
            return new MergedOptions
            {
                Authority = TC.AuthorityCommonTenant,
                ClientId = TC.ConfidentialClientId,
                ClientCredentials = new[]
                {
                    new CredentialDescription
                    {
                        SourceType = CredentialSource.CustomSignedAssertion,
                        CustomSignedAssertionProviderName = "OidcIdpSignedAssertion",
                        UseBoundCredential = useBoundCredential,
                    },
                },
            };
        }

        private static MergedOptions CreateOptionsWithCertificate(bool useBoundCredential)
        {
            return new MergedOptions
            {
                Authority = TC.AuthorityCommonTenant,
                ClientId = TC.ConfidentialClientId,
                ClientCredentials = new[]
                {
                    new CredentialDescription
                    {
                        SourceType = CredentialSource.StoreWithThumbprint,
                        CertificateThumbprint = "TEST-THUMBPRINT",
                        CertificateStorePath = "CurrentUser/My",
                        UseBoundCredential = useBoundCredential,
                    },
                },
            };
        }

        [Fact]
        public void GetApplicationKey_AgentCachePartitions_DoNotMutateOriginalOptions()
        {
            // Arrange
            const string parentAId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
            const string parentBId = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";
            const string agentAId = "cccccccc-cccc-cccc-cccc-cccccccccccc";
            const string agentBId = "dddddddd-dddd-dddd-dddd-dddddddddddd";
            MergedOptions original = CreateOptionsWithOidcSignedAssertion(useBoundCredential: false);
            original.ClientId = agentAId;
            string originalKey = TokenAcquisition.GetApplicationKey(original, isTokenBinding: false);
            var originalCcaOptions = original.ConfidentialClientApplicationOptions;
            var acquisition = Substitute.For<ITokenAcquisition>();
            AgentAcquisitionContext CreateContext(string blueprintId, string agentId) =>
                new(agentId, new MergedOptions { ClientId = blueprintId }, acquisition, "Blueprint");

            // Act
            MergedOptions parentA = original.WithAgentContext(CreateContext(parentAId, agentAId));
            MergedOptions parentB = original.WithAgentContext(CreateContext(parentBId, agentAId));
            MergedOptions agentB = original.WithAgentContext(CreateContext(parentAId, agentBId));
            agentB.ClientId = agentBId;
            MergedOptions aliasA = original.WithAgentContext(CreateContext(parentAId.ToUpperInvariant(), agentAId));

            // Assert
            Assert.Null(original.AgentContext);
            Assert.Equal(originalKey, TokenAcquisition.GetApplicationKey(original, isTokenBinding: false));
            Assert.NotSame(originalCcaOptions, parentA.ConfidentialClientApplicationOptions);
            Assert.Same(originalCcaOptions, original.ConfidentialClientApplicationOptions);
            Assert.Equal(original.ClientId, parentA.ClientId);
            Assert.Same(original.ClientCredentials, parentA.ClientCredentials);
            Assert.Equal(parentAId, parentA.AgentContext!.BlueprintClientId);
            Assert.Equal(parentAId, aliasA.AgentContext!.BlueprintClientId);
            Assert.NotEqual(parentA.AgentContext.BlueprintClientId, parentB.AgentContext!.BlueprintClientId);
            Assert.Equal(parentA.AgentContext.BlueprintClientId, agentB.AgentContext!.BlueprintClientId);
            Assert.Equal(originalKey + ":agent-blueprint:" + parentAId, TokenAcquisition.GetApplicationKey(parentA, isTokenBinding: false));
            Assert.Equal(
                TokenAcquisition.GetApplicationKey(parentA, isTokenBinding: false),
                TokenAcquisition.GetApplicationKey(aliasA, isTokenBinding: false));
            Assert.NotEqual(originalKey, TokenAcquisition.GetApplicationKey(parentA, isTokenBinding: false));
            Assert.NotEqual(
                TokenAcquisition.GetApplicationKey(parentA, isTokenBinding: false),
                TokenAcquisition.GetApplicationKey(parentB, isTokenBinding: false));
            Assert.NotEqual(
                TokenAcquisition.GetApplicationKey(parentA, isTokenBinding: false),
                TokenAcquisition.GetApplicationKey(agentB, isTokenBinding: false));
            Assert.Throws<ArgumentNullException>(() => CreateContext(null!, agentAId));
            Assert.Throws<ArgumentNullException>(() => CreateContext(parentAId, null!));
            Assert.Throws<ArgumentException>(() => CreateContext(string.Empty, agentAId));
            Assert.Throws<ArgumentException>(() => CreateContext(parentAId, " "));
            Assert.Throws<ArgumentNullException>(() => original.WithAgentContext(null!));
        }

        /// <summary>
        /// Regression guard: an unbound signed-assertion CCA (string client_assertion callback) and
        /// a bound signed-assertion CCA (ClientSignedAssertion callback) both build with
        /// isTokenBinding=false, so without a credential-wiring discriminator they collide on the
        /// same cache key and the second config silently reuses the first (incompatible) CCA.
        /// </summary>
        [Fact]
        public void GetApplicationKey_UnboundVsBoundSignedAssertion_ProduceDifferentKeys()
        {
            string unboundKey = TokenAcquisition.GetApplicationKey(
                CreateOptionsWithOidcSignedAssertion(useBoundCredential: false), isTokenBinding: false);
            string boundKey = TokenAcquisition.GetApplicationKey(
                CreateOptionsWithOidcSignedAssertion(useBoundCredential: true), isTokenBinding: false);

            Assert.NotEqual(unboundKey, boundKey);
        }

        /// <summary>
        /// The bearer key and the mTLS PoP (token-binding) key must differ so a failed
        /// token-binding acquisition invalidates the token-binding CCA key — not the bearer key.
        /// </summary>
        [Fact]
        public void GetApplicationKey_BearerVsTokenBinding_ProduceDifferentKeys()
        {
            MergedOptions options = CreateOptionsWithOidcSignedAssertion(useBoundCredential: false);

            string bearerKey = TokenAcquisition.GetApplicationKey(options, isTokenBinding: false);
            string bindingKey = TokenAcquisition.GetApplicationKey(options, isTokenBinding: true);

            Assert.NotEqual(bearerKey, bindingKey);
        }

        /// <summary>
        /// Regression guard for mixed multi-credential arrays: `[A unbound, B bound]` and
        /// `[A bound, B unbound]` are the same two credentials with the bound flag on different
        /// positions. Because `CredentialDescription.Id` does not encode `UseBoundCredential`, a
        /// single "any bound" bit would collide; the per-credential marker must distinguish them.
        /// </summary>
        [Fact]
        public void GetApplicationKey_MixedBoundPosition_ProduceDifferentKeys()
        {
            MergedOptions AboundBunbound = new()
            {
                Authority = TC.AuthorityCommonTenant,
                ClientId = TC.ConfidentialClientId,
                ClientCredentials = new[]
                {
                    new CredentialDescription { SourceType = CredentialSource.CustomSignedAssertion, CustomSignedAssertionProviderName = "A", UseBoundCredential = true },
                    new CredentialDescription { SourceType = CredentialSource.CustomSignedAssertion, CustomSignedAssertionProviderName = "B", UseBoundCredential = false },
                },
            };
            MergedOptions AunboundBbound = new()
            {
                Authority = TC.AuthorityCommonTenant,
                ClientId = TC.ConfidentialClientId,
                ClientCredentials = new[]
                {
                    new CredentialDescription { SourceType = CredentialSource.CustomSignedAssertion, CustomSignedAssertionProviderName = "A", UseBoundCredential = false },
                    new CredentialDescription { SourceType = CredentialSource.CustomSignedAssertion, CustomSignedAssertionProviderName = "B", UseBoundCredential = true },
                },
            };

            Assert.NotEqual(
                TokenAcquisition.GetApplicationKey(AboundBunbound, isTokenBinding: false),
                TokenAcquisition.GetApplicationKey(AunboundBbound, isTokenBinding: false));
        }

        /// <summary>
        /// Regression guard for the certificate path: UseBoundCredential also changes the certificate
        /// wiring (WithCertificate + SendCertificateOverMtls vs. plain WithCertificate), so a bound
        /// certificate configuration must not collide on the same cache key with an otherwise-identical
        /// unbound one.
        /// </summary>
        [Fact]
        public void GetApplicationKey_UnboundVsBoundCertificate_ProduceDifferentKeys()
        {
            string unboundKey = TokenAcquisition.GetApplicationKey(
                CreateOptionsWithCertificate(useBoundCredential: false), isTokenBinding: false);
            string boundKey = TokenAcquisition.GetApplicationKey(
                CreateOptionsWithCertificate(useBoundCredential: true), isTokenBinding: false);

            Assert.NotEqual(unboundKey, boundKey);
        }

        #endregion

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void VerifyCorrectBooleans(
           bool sendx5c)
        {
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                Authority = TC.AuthorityCommonTenant,
                ClientId = TC.ConfidentialClientId,
                SendX5C = sendx5c,
            });

            _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
            {
                Instance = TC.AadInstance,
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                ClientSecret = TC.ClientSecret,
#pragma warning restore CS0618
            });

            BuildTheRequiredServices();
            MergedOptions mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);

            InitializeTokenAcquisitionObjects();

            if (sendx5c)
            {
                Assert.True(mergedOptions.SendX5C);
            }
            else
            {
                Assert.False(mergedOptions.SendX5C);
            }
        }

        [Fact]
        public void TestParseAuthorityIfNecessary()
        {
            // Arrange
            MergedOptions mergedOptions = new()
            {
                Authority = TC.AuthorityWithTenantSpecified,
                TenantId = TC.TenantIdAsGuid,
                Instance = TC.AadInstance
            };

            // Act
            MergedOptions.ParseAuthorityIfNecessary(mergedOptions);

            // Assert
            Assert.Equal(TC.AuthorityWithTenantSpecified, mergedOptions.Authority);
            Assert.Equal(TC.AadInstance, mergedOptions.Instance);
            Assert.Equal(TC.TenantIdAsGuid, mergedOptions.TenantId);
        }

        [Fact]
        public void TestParseAuthorityIfNecessary_CIAM()
        {
            MergedOptions mergedOptions = new()
            {
                Authority = TC.CIAMAuthorityV2,
                PreserveAuthority = true
            };

            MergedOptions.ParseAuthorityIfNecessary(mergedOptions);

            Assert.Equal(TC.CIAMAuthorityV2, mergedOptions.Authority);
            Assert.Equal(TC.CIAMAuthorityV2, mergedOptions.Instance);
            Assert.Null(mergedOptions.TenantId);
        }

        [Fact]
        public void TestParseAuthority_PreserveAuthorityFalse_CIAM()
        {
            MergedOptions mergedOptions = new()
            {
                Authority = TC.CIAMAuthority,
                PreserveAuthority = false
            };

            MergedOptions.ParseAuthorityIfNecessary(mergedOptions);

            Assert.Equal(TC.CIAMAuthority, mergedOptions.Authority);
            Assert.Equal(TC.CIAMInstance, mergedOptions.Instance);
            Assert.Equal(TC.CIAMTenant, mergedOptions.TenantId);
        }

        [Fact]
        public void TestParseAuthorityIfNecessary_V2Authority()
        {
            MergedOptions mergedOptions = new()
            {
                Authority = TC.AuthorityWithTenantSpecifiedWithV2,
                PreserveAuthority = false
            };

            MergedOptions.ParseAuthorityIfNecessary(mergedOptions);

            Assert.Equal(TC.AuthorityWithTenantSpecifiedWithV2, mergedOptions.Authority);
            Assert.Equal(TC.AadInstance, mergedOptions.Instance);
            Assert.Equal(TC.TenantIdAsGuid, mergedOptions.TenantId);
        }

        [Fact]
        public void TestParseAuthorityIfNecessary_NoUriScheme()
        {
            var tenantId = TC.TenantIdAsGuid.ToString();
            var instance = "myauthorityisbetter.fyi";
            var authority = $"{instance}/{tenantId}/v2.0";

            MergedOptions mergedOptions = new()
            {
                Authority = authority,
                PreserveAuthority = false
            };

            MergedOptions.ParseAuthorityIfNecessary(mergedOptions);

            Assert.Equal(authority, mergedOptions.Authority);
            Assert.Equal(tenantId, mergedOptions.TenantId);
            Assert.Equal(instance, mergedOptions.Instance);
        }

        [Fact]
        public void TestParseAuthorityIfNecessary_NoTenantId()
        {
            var instance = "myauthorityisbetter.fyi";
            var authority = $"https://{instance}";

            MergedOptions mergedOptions = new()
            {
                Authority = authority,
                PreserveAuthority = false
            };

            MergedOptions.ParseAuthorityIfNecessary(mergedOptions);

            Assert.Equal(authority, mergedOptions.Authority);
            Assert.Null(mergedOptions.TenantId);
            Assert.Null(mergedOptions.Instance);
        }

        [Fact]
        public void MergeExtraQueryParametersTest()
        {
            // Arrange
            var mergedOptions = new MergedOptions
            {
                ExtraQueryParameters = new Dictionary<string, string>
            {
                { "key1", "value1" },
                { "key2", "value2" }
            }
            };
            var tokenAcquisitionOptions = new TokenAcquisitionOptions
            {
                ExtraQueryParameters = new Dictionary<string, string>
            {
                { "key1", "newvalue1" },
                { "key3", "value3" }
            }
            };

            // Act
            var mergedDict = TokenAcquisition.MergeExtraQueryParameters(mergedOptions, tokenAcquisitionOptions);


            // Assert
            Assert.Equal(3, mergedDict!.Count);
            Assert.Equal("newvalue1", mergedDict["key1"].value);
            Assert.Equal("value2", mergedDict["key2"].value);
            Assert.Equal("value3", mergedDict["key3"].value);
        }

        [Fact]
        public void MergeExtraQueryParameters_TokenAcquisitionOptionsNull_Test()
        {
            // Arrange
            var mergedOptions = new MergedOptions
            {
                ExtraQueryParameters = new Dictionary<string, string>
            {
                { "key1", "value1" },
                { "key2", "value2" }
            }
            };
            var tokenAcquisitionOptions = new TokenAcquisitionOptions
            {
                ExtraQueryParameters = null,
            };

            // Act
            var mergedDict = TokenAcquisition.MergeExtraQueryParameters(mergedOptions, tokenAcquisitionOptions);

            // Assert
            Assert.Equal("value1", mergedDict!["key1"].value);
            Assert.Equal("value2", mergedDict["key2"].value);
        }

        [Fact]
        public void MergeExtraQueryParameters_MergedOptionsNull_Test()
        {
            // Arrange
            var mergedOptions = new MergedOptions
            {
                ExtraQueryParameters = null,
            };
            var tokenAcquisitionOptions = new TokenAcquisitionOptions
            {
                ExtraQueryParameters = null,
            };

            // Act
            var mergedDict = TokenAcquisition.MergeExtraQueryParameters(mergedOptions, tokenAcquisitionOptions);

            // Assert
            Assert.Null(mergedDict);
        }

        [Theory]
        [InlineData("https://localhost:1234")]
        [InlineData("")]
        [InlineData(null)]
        public void ManagedIdCacheKey_Test(string? clientId)
        {
            // Arrange
            string defaultKey = "SYSTEM";
            ManagedIdentityOptions managedIdentityOptions = new()
            {
                UserAssignedClientId = clientId
            };

            // Act
            string key = TokenAcquisition.GetCacheKeyForManagedId(managedIdentityOptions);

            // Assert
            if (string.IsNullOrEmpty(clientId))
            {
                Assert.Equal(defaultKey, key);
            }
            else
            {
                Assert.Equal(clientId, key);
            }
        }

        [Theory]
        [InlineData("https://localhost:1234")]
        [InlineData("")]
        [InlineData(null)]
        public async Task GetOrBuildManagedIdentity_TestAsync(string? clientId)
        {
            // Arrange
            ManagedIdentityOptions managedIdentityOptions = new()
            {
                UserAssignedClientId = clientId
            };
            MergedOptions mergedOptions = new();
            BuildTheRequiredServices();
            InitializeTokenAcquisitionObjects();

            // Act
            var app1 =
                await _tokenAcquisition.GetOrBuildManagedIdentityApplicationAsync(mergedOptions, managedIdentityOptions);
            var app2 =
                await _tokenAcquisition.GetOrBuildManagedIdentityApplicationAsync(mergedOptions, managedIdentityOptions);

            // Assert
            Assert.Same(app1, app2);
        }

        [Theory]
        [InlineData("https://localhost:1234")]
        [InlineData(null)]
        public async Task GetOrBuildManagedIdentity_TestConcurrencyAsync(string? clientId)
        {
            // Arrange
            ThreadPool.GetMaxThreads(out int maxThreads, out int _);
            ConcurrentBag<IManagedIdentityApplication> appsBag = [];
            CountdownEvent taskStartGate = new(maxThreads);
            CountdownEvent threadsDone = new(maxThreads);
            ManagedIdentityOptions managedIdentityOptions = new()
            {
                UserAssignedClientId = clientId
            };
            MergedOptions mergedOptions = new();
            BuildTheRequiredServices();
            InitializeTokenAcquisitionObjects();

            // Act
            for (int i = 0; i < maxThreads; i++)
            {
#pragma warning disable VSTHRD101 // Avoid unsupported async delegates
                Thread thread = new(async () =>
                {
                    try
                    {
                        // Signal that the thread is ready to start and wait for the other threads to be ready.
                        taskStartGate.Signal();
                        taskStartGate.Wait();

                        // Add the application to the bag
                        appsBag.Add(await _tokenAcquisition.GetOrBuildManagedIdentityApplicationAsync(mergedOptions, managedIdentityOptions));
                    }
                    finally
                    {
                        // No matter what happens, signal that the thread is done so the test doesn't get stuck.
                        threadsDone.Signal();
                    }
                });
#pragma warning restore VSTHRD101 // Avoid unsupported async delegates
                thread.Start();
            }
            threadsDone.Wait();
            var testApp = await _tokenAcquisition.GetOrBuildManagedIdentityApplicationAsync(mergedOptions, managedIdentityOptions);

            // Assert
            Assert.True(appsBag.Count == maxThreads, "Not all threads put objects in the concurrent bag");
            foreach (IManagedIdentityApplication app in appsBag)
            {
                Assert.Same(testApp, app);
            }
        }

        [Fact]
        public async Task BuildConfidentialClient_ClientClaimsAppearInClientAssertionAsync()
        {
            // Arrange
            var tenantId = Guid.NewGuid().ToString();
            var clientId = Guid.NewGuid().ToString();
            var instance = "https://login.microsoftonline.com/";

            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            var req = new System.Security.Cryptography.X509Certificates.CertificateRequest(
                $"CN=TestClaimsCert", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
            var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));

            var credential = CertificateDescription.FromCertificate(cert);
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                Instance = instance,
                TenantId = tenantId,
                ClientId = clientId,
                ClientCredentials = new[] { credential }
            });
            _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
            {
                Instance = instance,
                ClientId = clientId,
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                ClientSecret = "ignored"
#pragma warning restore CS0618
            });

            var customClaims = new Dictionary<string, string>
            {
                { "custom_claim_one", "value_one" },
                { "custom_claim_two", "value_two" }
            };

            var tokenAcquisitionOptions = new TokenAcquisitionOptions
            {
                ExtraParameters = new Dictionary<string, object>
                {
                    { "IDWEB_CLIENT_ASSERTION_CLAIMS", JsonSerializer.Serialize(customClaims) }
                }
            };

            var capturingHandler = new CapturingHandler(instance.TrimEnd('/') + "/" + tenantId);
            var httpClientFactory = new CapturingMsalHttpClientFactory(new HttpClient(capturingHandler));

            // Build service collection
            var services = new ServiceCollection();
            services.AddTransient(provider => _microsoftIdentityOptionsMonitor);
            services.AddTransient(provider => _applicationOptionsMonitor);
            services.Configure<MergedOptions>(o => { });
            services.AddTokenAcquisition();
            services.AddLogging();
            services.AddAuthentication();
            services.AddMemoryCache();
            services.AddHttpClient();
            services.AddSingleton<IMsalHttpClientFactory>(httpClientFactory);
            _provider = services.BuildServiceProvider();

            InitializeTokenAcquisitionObjects();

            var mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);

            // Act first token acquisition (network call expected)
            await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, false);
            var result = await _tokenAcquisition.GetAuthenticationResultForAppAsync(
                scope: "https://graph.microsoft.com/.default",
                authenticationScheme: OpenIdConnectDefaults.AuthenticationScheme,
                tenant: tenantId,
                tokenAcquisitionOptions: tokenAcquisitionOptions);

            // Assert first network call produced client assertion with claims
            Assert.NotNull(result.AccessToken);
            Assert.False(string.IsNullOrEmpty(capturingHandler.CapturedClientAssertion));
            var payloadJson = DecodeJwtPayload(capturingHandler.CapturedClientAssertion!);
            Assert.Contains("value_one", payloadJson, StringComparison.Ordinal);
            Assert.Contains("value_two", payloadJson, StringComparison.Ordinal);

            // Second call should be served from cache: no new network request, no new assertion captured
            capturingHandler.ResetCapture();
            var result2 = await _tokenAcquisition.GetAuthenticationResultForAppAsync(
                scope: "https://graph.microsoft.com/.default",
                authenticationScheme: OpenIdConnectDefaults.AuthenticationScheme,
                tenant: tenantId,
                tokenAcquisitionOptions: tokenAcquisitionOptions);
            Assert.NotNull(result2.AccessToken);
            Assert.True(string.IsNullOrEmpty(capturingHandler.CapturedClientAssertion));
        }

        [Fact]
        public async Task ClientClaims_Cached_NoSecondNetworkCallAsync()
        {
            // Arrange: initial build with claims
            var tenantId = Guid.NewGuid().ToString();
            var clientId = Guid.NewGuid().ToString();
            var instance = "https://login.microsoftonline.com/";
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            var req = new System.Security.Cryptography.X509Certificates.CertificateRequest(
                "CN=OptionACacheCert", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
            var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
            var credential = CertificateDescription.FromCertificate(cert);
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                Instance = instance,
                TenantId = tenantId,
                ClientId = clientId,
                ClientCredentials = new[] { credential }
            });
            _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
            {
                Instance = instance,
                ClientId = clientId,
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                ClientSecret = "ignored"
#pragma warning restore CS0618
            });
            var customClaims = new Dictionary<string, string>
            {
                { "custom_claim_one", "value_one" },
                { "custom_claim_two", "value_two" }
            };
            var tokenAcquisitionOptions = new TokenAcquisitionOptions
            {
                ExtraParameters = new Dictionary<string, object> { { "IDWEB_CLIENT_ASSERTION_CLAIMS", JsonSerializer.Serialize(customClaims) } }
            };
            var capturingHandler = new CapturingHandler(instance.TrimEnd('/') + "/" + tenantId);
            var httpClientFactory = new CapturingMsalHttpClientFactory(new HttpClient(capturingHandler));
            var services = new ServiceCollection();
            services.AddTransient(provider => _microsoftIdentityOptionsMonitor);
            services.AddTransient(provider => _applicationOptionsMonitor);
            services.Configure<MergedOptions>(o => { });
            services.AddTokenAcquisition();
            services.AddLogging();
            services.AddAuthentication();
            services.AddMemoryCache();
            services.AddHttpClient();
            services.AddSingleton<IMsalHttpClientFactory>(httpClientFactory);
            _provider = services.BuildServiceProvider();
            InitializeTokenAcquisitionObjects();
            var mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, false);
            var first = await _tokenAcquisition.GetAuthenticationResultForAppAsync("https://graph.microsoft.com/.default", OpenIdConnectDefaults.AuthenticationScheme, tenantId, tokenAcquisitionOptions);
            Assert.NotNull(first.AccessToken);
            Assert.False(string.IsNullOrEmpty(capturingHandler.CapturedClientAssertion));
            var payloadJson = DecodeJwtPayload(capturingHandler.CapturedClientAssertion!);
            Assert.Contains("value_one", payloadJson, StringComparison.Ordinal);
            capturingHandler.ResetCapture();
            var second = await _tokenAcquisition.GetAuthenticationResultForAppAsync("https://graph.microsoft.com/.default", OpenIdConnectDefaults.AuthenticationScheme, tenantId, tokenAcquisitionOptions);
            Assert.NotNull(second.AccessToken);
            // Option A expectation: cached token => no new client_assertion sent
            Assert.True(string.IsNullOrEmpty(capturingHandler.CapturedClientAssertion));
            Assert.Equal(first.AccessToken, second.AccessToken); // token from cache
        }

        [Fact]
        public async Task ClientClaims_ForceRefresh_NewAssertionAsync()
        {
            // Arrange similar to Option A
            var tenantId = Guid.NewGuid().ToString();
            var clientId = Guid.NewGuid().ToString();
            var instance = "https://login.microsoftonline.com/";
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            var req = new System.Security.Cryptography.X509Certificates.CertificateRequest(
                "CN=OptionBForceRefreshCert", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
            var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
            var credential = CertificateDescription.FromCertificate(cert);
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                Instance = instance,
                TenantId = tenantId,
                ClientId = clientId,
                ClientCredentials = new[] { credential }
            });
            _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
            {
                Instance = instance,
                ClientId = clientId,
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                ClientSecret = "ignored"
#pragma warning restore CS0618
            });
            var customClaims = new Dictionary<string, string> { { "claimX", "claimXValue" } };
            var tokenAcquisitionOptions = new TokenAcquisitionOptions
            {
                ExtraParameters = new Dictionary<string, object> { { "IDWEB_CLIENT_ASSERTION_CLAIMS", JsonSerializer.Serialize(customClaims) } }
            };
            var forceOptions = new TokenAcquisitionOptions
            {
                ForceRefresh = true,
                ExtraParameters = new Dictionary<string, object> { { "IDWEB_CLIENT_ASSERTION_CLAIMS", JsonSerializer.Serialize(customClaims) } }
            };
            var capturingHandler = new CapturingHandler(instance.TrimEnd('/') + "/" + tenantId);
            var httpClientFactory = new CapturingMsalHttpClientFactory(new HttpClient(capturingHandler));
            var services = new ServiceCollection();
            services.AddTransient(provider => _microsoftIdentityOptionsMonitor);
            services.AddTransient(provider => _applicationOptionsMonitor);
            services.Configure<MergedOptions>(o => { });
            services.AddTokenAcquisition();
            services.AddLogging();
            services.AddAuthentication();
            services.AddMemoryCache();
            services.AddHttpClient();
            services.AddSingleton<IMsalHttpClientFactory>(httpClientFactory);
            _provider = services.BuildServiceProvider();
            InitializeTokenAcquisitionObjects();
            var mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, false);
            var first = await _tokenAcquisition.GetAuthenticationResultForAppAsync("https://graph.microsoft.com/.default", OpenIdConnectDefaults.AuthenticationScheme, tenantId, tokenAcquisitionOptions);
            Assert.NotNull(first.AccessToken);
            Assert.False(string.IsNullOrEmpty(capturingHandler.CapturedClientAssertion));
            var firstAssertion = capturingHandler.CapturedClientAssertion;
            capturingHandler.ResetCapture();
            // Option B
            var second = await _tokenAcquisition.GetAuthenticationResultForAppAsync("https://graph.microsoft.com/.default", OpenIdConnectDefaults.AuthenticationScheme, tenantId, forceOptions);
            Assert.NotNull(second.AccessToken);
            // New network call expected (assertion recaptured)
            Assert.False(string.IsNullOrEmpty(capturingHandler.CapturedClientAssertion));
            var payload2 = DecodeJwtPayload(capturingHandler.CapturedClientAssertion!);
            Assert.Contains("claimXValue", payload2, StringComparison.Ordinal);
            // But assertions should differ (signed each time by MSAL with new exp etc.)
            Assert.NotEqual(firstAssertion, capturingHandler.CapturedClientAssertion);
        }

        [Fact]
        public async Task ClientClaims_ChangedClaimsNotAppliedWithoutRebuildAsync()
        {
            // Arrange initial app with initial claims
            var tenantId = Guid.NewGuid().ToString();
            var clientId = Guid.NewGuid().ToString();
            var instance = "https://login.microsoftonline.com/";
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            var req = new System.Security.Cryptography.X509Certificates.CertificateRequest(
                "CN=OptionCChangedClaimsCert", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
            var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
            var credential = CertificateDescription.FromCertificate(cert);
            _microsoftIdentityOptionsMonitor = new TestOptionsMonitor<MicrosoftIdentityOptions>(new MicrosoftIdentityOptions
            {
                Instance = instance,
                TenantId = tenantId,
                ClientId = clientId,
                ClientCredentials = new[] { credential }
            });
            _applicationOptionsMonitor = new TestOptionsMonitor<ConfidentialClientApplicationOptions>(new ConfidentialClientApplicationOptions
            {
                Instance = instance,
                ClientId = clientId,
#pragma warning disable CS0618 // Intentionally exercise legacy MSAL options.
                ClientSecret = "ignored"
#pragma warning restore CS0618
            });
            var initialClaims = new Dictionary<string, string> { { "c1", "v1" } };
            var initialOptions = new TokenAcquisitionOptions
            {
                ExtraParameters = new Dictionary<string, object> { { "IDWEB_CLIENT_ASSERTION_CLAIMS", JsonSerializer.Serialize(initialClaims) } }
            };
            var capturingHandler = new CapturingHandler(instance.TrimEnd('/') + "/" + tenantId);
            var httpClientFactory = new CapturingMsalHttpClientFactory(new HttpClient(capturingHandler));
            var services = new ServiceCollection();
            services.AddTransient(provider => _microsoftIdentityOptionsMonitor);
            services.AddTransient(provider => _applicationOptionsMonitor);
            services.Configure<MergedOptions>(o => { });
            services.AddTokenAcquisition();
            services.AddLogging();
            services.AddAuthentication();
            services.AddMemoryCache();
            services.AddHttpClient();
            services.AddSingleton<IMsalHttpClientFactory>(httpClientFactory);
            _provider = services.BuildServiceProvider();
            InitializeTokenAcquisitionObjects();
            var mergedOptions = _provider.GetRequiredService<IMergedOptionsStore>().Get(OpenIdConnectDefaults.AuthenticationScheme);
            MergedOptions.UpdateMergedOptionsFromMicrosoftIdentityOptions(_microsoftIdentityOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            MergedOptions.UpdateMergedOptionsFromConfidentialClientApplicationOptions(_applicationOptionsMonitor.Get(OpenIdConnectDefaults.AuthenticationScheme), mergedOptions);
            await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, false);
            var first = await _tokenAcquisition.GetAuthenticationResultForAppAsync("https://graph.microsoft.com/.default", OpenIdConnectDefaults.AuthenticationScheme, tenantId, initialOptions);
            Assert.False(string.IsNullOrEmpty(capturingHandler.CapturedClientAssertion));
            var firstPayload = DecodeJwtPayload(capturingHandler.CapturedClientAssertion!);
            Assert.Contains("v1", firstPayload, StringComparison.Ordinal);
            // Attempt to change claims (should not affect cached app)
            var newClaims = new Dictionary<string, string> { { "c1", "v2" }, { "c2", "vNew" } };
            var newOptions = new TokenAcquisitionOptions
            {
                ForceRefresh = true,
                ExtraParameters = new Dictionary<string, object> { { "IDWEB_CLIENT_ASSERTION_CLAIMS", JsonSerializer.Serialize(newClaims) } }
            };
            // Call GetOrBuild again with new claims
            var app2 = await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, false);
            // Same instance expected
            Assert.Same(app2, await _tokenAcquisition.GetOrBuildConfidentialClientApplicationAsync(mergedOptions, false));
            capturingHandler.ResetCapture();
            var second = await _tokenAcquisition.GetAuthenticationResultForAppAsync("https://graph.microsoft.com/.default", OpenIdConnectDefaults.AuthenticationScheme, tenantId, newOptions);
            Assert.False(string.IsNullOrEmpty(capturingHandler.CapturedClientAssertion));
            var secondPayload = DecodeJwtPayload(capturingHandler.CapturedClientAssertion!);
            // Validate old value still present and new ones absent
            Assert.Contains("v2", secondPayload, StringComparison.Ordinal);
            Assert.DoesNotContain("v1", secondPayload, StringComparison.Ordinal);
        }

        private static string DecodeJwtPayload(string jwt)
        {
            var parts = jwt.Split('.');
            Assert.True(parts.Length >= 2, "JWT format invalid");
            string payload = parts[1];
            // Base64Url decode
            string padded = payload.Replace('-', '+').Replace('_', '/');
            switch (padded.Length % 4)
            {
                case 2: padded += "=="; break;
                case 3: padded += "="; break;
            }
            var bytes = Convert.FromBase64String(padded);
            return System.Text.Encoding.UTF8.GetString(bytes);
        }

        private class CapturingMsalHttpClientFactory : IMsalHttpClientFactory
        {
            private readonly HttpClient _httpClient;
            public CapturingMsalHttpClientFactory(HttpClient httpClient) => _httpClient = httpClient;
            public HttpClient GetHttpClient() => _httpClient;
        }

        private class CapturingHandler : HttpMessageHandler
        {
            private readonly string _authorityBase;
            public string? CapturedClientAssertion {get; private set; }
            public CapturingHandler(string authorityBase) => _authorityBase = authorityBase.TrimEnd('/');
            public void ResetCapture() => CapturedClientAssertion = null;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var uri = request.RequestUri!.ToString();
                if (uri.EndsWith("/.well-known/openid-configuration", StringComparison.OrdinalIgnoreCase))
                {
                    var json = $"{{ \"token_endpoint\": \"{_authorityBase}/oauth2/v2.0/token\", \"issuer\": \"{_authorityBase}/\" }}";
                    return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
                    };
                }
                if (uri.EndsWith("/oauth2/v2.0/token", StringComparison.OrdinalIgnoreCase))
                {
                    var body = await request.Content!.ReadAsStringAsync();
                    foreach (var kv in body.Split('&'))
                    {
                        var pair = kv.Split('=');
                        if (pair.Length == 2 && pair[0] == "client_assertion")
                        {
                            CapturedClientAssertion = Uri.UnescapeDataString(pair[1]);
                        }
                    }
                    var tokenResponse = "{ \"access_token\": \"at\", \"expires_in\": 3600, \"token_type\": \"Bearer\" }";
                    return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StringContent(tokenResponse, System.Text.Encoding.UTF8, "application/json")
                    };
                }
                return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
            }
        }
    }
}
