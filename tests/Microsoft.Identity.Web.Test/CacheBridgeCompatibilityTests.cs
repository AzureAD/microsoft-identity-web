// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web.Test.Common;
using Microsoft.Identity.Web.Test.Common.Mocks;
using Microsoft.Identity.Web.TestOnly;
using Microsoft.Identity.Web.TokenCacheProviders.Distributed;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Microsoft.Identity.Web.Test
{
    /// <summary>
    /// Regression tests for sharing a distributed token cache between application versions that do and
    /// do not send caller SDK telemetry (caller-sdk-id / caller-sdk-ver) as extra query parameters.
    /// Telemetry must never partition the token cache.
    /// </summary>
    [Collection(nameof(TokenAcquirerFactorySingletonProtection))]
    public class CacheBridgeCompatibilityTests
    {
        private const string UserScope = "User.Read";
        private const string AppScope = "https://graph.microsoft.com/.default";
        private const string SessionKey = "cache-bridge-session";
        private const string CallerSdkIdKey = "caller-sdk-id";
        private const string CallerSdkVersionKey = "caller-sdk-ver";
        private const string MultipleTokensMatched = "multiple_matching_tokens_detected";

        [Fact]
        public async Task LrObo_TelemetryThenPlain_OneTokenRequest()
        {
            // Arrange
            using var context = new BridgeTestContext();

            // Act
            await context.LongRunningOboAsync(withUser: true, withTelemetry: true);
            await context.LongRunningOboAsync(withUser: false, withTelemetry: false);

            // Assert
            Assert.Equal(1, context.Http.TokenRequestCount);
        }

        [Fact]
        public async Task LrObo_PlainThenTelemetry_OneTokenRequest()
        {
            // Arrange
            using var context = new BridgeTestContext();

            // Act
            await context.LongRunningOboAsync(withUser: true, withTelemetry: false);
            await context.LongRunningOboAsync(withUser: false, withTelemetry: true);

            // Assert
            Assert.Equal(1, context.Http.TokenRequestCount);
        }

        [Fact]
        public async Task AppToken_TelemetryThenPlain_OneTokenRequest()
        {
            // Arrange
            using var context = new BridgeTestContext();

            // Act
            await context.AppTokenAsync(withTelemetry: true);
            await context.AppTokenAsync(withTelemetry: false);

            // Assert
            Assert.Equal(1, context.Http.TokenRequestCount);
        }

        [Fact]
        public async Task CachedBlob_HasNoCallerSdkComponents()
        {
            // Arrange
            using var context = new BridgeTestContext();

            // Act
            await context.LongRunningOboAsync(withUser: true, withTelemetry: true);
            await context.AppTokenAsync(withTelemetry: true);

            // Assert
            Assert.Equal(2, context.Http.TokenRequestCount);
            Assert.NotEmpty(context.Cache.WrittenKeys);
            foreach (string key in context.Cache.WrittenKeys)
            {
                Assert.DoesNotContain("caller-sdk", key, StringComparison.OrdinalIgnoreCase);
                string json = context.Cache.ReadJson(key);
                Assert.DoesNotContain("caller-sdk", json, StringComparison.OrdinalIgnoreCase);
                foreach (JsonObject accessToken in GetAccessTokens(JsonNode.Parse(json)!.AsObject()))
                {
                    Assert.Null(accessToken["ext"]);
                }
            }
        }

        [Fact]
        public async Task SeededPlainAndTelemetry_ReturnsPlainWithoutHttp()
        {
            // Arrange: a plain token (P) written by this version plus a telemetry-keyed token (X0)
            // written by an earlier version into the same partition.
            using var context = new BridgeTestContext();
            string plainToken = await context.LongRunningOboAsync(withUser: true, withTelemetry: false);
            context.SeedClone("legacy-telemetry-token", LegacyTelemetryComponents());

            // Act
            string token = await context.LongRunningOboAsync(withUser: false, withTelemetry: false);

            // Assert
            Assert.Equal(1, context.Http.TokenRequestCount);
            Assert.Equal(plainToken, token);
        }

        [Fact]
        public async Task SeededTelemetryOnly_ReturnsWithoutHttp()
        {
            // Arrange: only a telemetry-keyed token (X0) written by an earlier version is cached.
            using var context = new BridgeTestContext();
            await context.LongRunningOboAsync(withUser: true, withTelemetry: false);
            context.ReplaceWithClone("legacy-telemetry-token", LegacyTelemetryComponents());

            // Act
            string token = await context.LongRunningOboAsync(withUser: false, withTelemetry: false);

            // Assert
            Assert.Equal(1, context.Http.TokenRequestCount);
            Assert.Equal("legacy-telemetry-token", token);
        }

        [Fact]
        public async Task SeededPlainAndGenuine_ReturnsPlain()
        {
            // Arrange: a plain token (P) and a token keyed by a genuine (non-telemetry) component.
            using var context = new BridgeTestContext();
            string plainToken = await context.LongRunningOboAsync(withUser: true, withTelemetry: false);
            context.SeedClone("genuine-component-token", new Dictionary<string, string> { ["custom-component"] = "B" });

            // Act
            string token = await context.LongRunningOboAsync(withUser: false, withTelemetry: false);

            // Assert
            Assert.Equal(1, context.Http.TokenRequestCount);
            Assert.Equal(plainToken, token);
        }

        [Fact]
        public async Task SeededDuplicatePlain_ThrowsMmt()
        {
            // Arrange: two plain tokens whose scopes both satisfy the request. This ambiguity is
            // not caused by telemetry and is still reported.
            using var context = new BridgeTestContext();
            await context.LongRunningOboAsync(withUser: true, withTelemetry: false);
            context.SeedClone("overlapping-plain-token", components: null, target: UserScope + " User.Write");

            // Act
            var exception = await Assert.ThrowsAsync<MsalClientException>(
                () => context.LongRunningOboAsync(withUser: false, withTelemetry: false));

            // Assert
            Assert.Equal(MultipleTokensMatched, exception.ErrorCode);
            Assert.Equal(1, context.Http.TokenRequestCount);
        }

        private static Dictionary<string, string> LegacyTelemetryComponents()
        {
            return new Dictionary<string, string>
            {
                [CallerSdkIdKey] = "IdWeb_1",
                [CallerSdkVersionKey] = "4.9.0.0",
            };
        }

        private static IEnumerable<JsonObject> GetAccessTokens(JsonObject cache)
        {
            if (cache["AccessToken"] is JsonObject accessTokens)
            {
                return accessTokens.Select(pair => pair.Value!.AsObject()).ToList();
            }

            return Enumerable.Empty<JsonObject>();
        }

        private sealed class BridgeTestContext : IDisposable
        {
            private readonly IServiceProvider _serviceProvider;
            private readonly ClaimsPrincipal _user;

            public BridgeTestContext()
            {
                TokenAcquirerFactoryTesting.ResetTokenAcquirerFactoryInTest();
                TokenAcquirerFactory factory = TokenAcquirerFactory.GetDefaultInstance();
                factory.Services.Configure<MicrosoftIdentityApplicationOptions>(options =>
                {
                    options.Instance = "https://login.microsoftonline.com/";
                    options.TenantId = "testTenantId";
                    options.ClientId = "testClientId";
                    options.ClientCredentials = [new CredentialDescription
                    {
                        SourceType = CredentialSource.ClientSecret,
                        ClientSecret = "test-secret",
                    }];
                });

                Http = new CountingHttpClientFactory();
                Cache = new RecordingDistributedCache();
                factory.Services.AddSingleton<IMsalHttpClientFactory>(Http);
                factory.Services.AddSingleton<IDistributedCache>(Cache);
                factory.Services.AddDistributedTokenCaches();
                factory.Services.Configure<MsalDistributedTokenCacheAdapterOptions>(options =>
                {
                    options.DisableL1Cache = true;
                    options.Encrypt = false;
                });
                factory.Services.AddScoped<IAuthorizationHeaderProvider, DefaultAuthorizationHeaderProvider>();
                _serviceProvider = factory.Build();

                var identity = new CaseSensitiveClaimsIdentity(
                    new[] { new Claim(ClaimTypes.Name, "testuser@contoso.com") },
                    "TestAuth")
                {
                    BootstrapContext = CreateTestJwt(),
                };
                _user = new ClaimsPrincipal(identity);
            }

            public CountingHttpClientFactory Http { get; }

            public RecordingDistributedCache Cache { get; }

            public string? UserCacheKey { get; private set; }

            public async Task<string> LongRunningOboAsync(bool withUser, bool withTelemetry)
            {
                var options = new AuthorizationHeaderProviderOptions
                {
                    AcquireTokenOptions = new AcquireTokenOptions
                    {
                        LongRunningWebApiSessionKey = SessionKey,
                        ExtraQueryParameters = withTelemetry ? DownstreamApiTelemetry() : null,
                    },
                };

                var provider = _serviceProvider.GetRequiredService<IAuthorizationHeaderProvider>();
                string header = await provider.CreateAuthorizationHeaderForUserAsync(
                    new[] { UserScope },
                    options,
                    withUser ? _user : null);

                UserCacheKey ??= Cache.LastWrittenKey;
                return StripScheme(header);
            }

            public async Task<string> AppTokenAsync(bool withTelemetry)
            {
                var options = new AuthorizationHeaderProviderOptions
                {
                    AcquireTokenOptions = new AcquireTokenOptions
                    {
                        ExtraQueryParameters = withTelemetry ? DownstreamApiTelemetry() : null,
                    },
                };

                var provider = _serviceProvider.GetRequiredService<IAuthorizationHeaderProvider>();
                string header = await provider.CreateAuthorizationHeaderForAppAsync(AppScope, options);
                return StripScheme(header);
            }

            /// <summary>
            /// Adds a copy of the cached user access token with a different secret and, optionally,
            /// additional cache key components and scopes. MSAL recomputes the item key on load.
            /// </summary>
            public void SeedClone(string secret, IDictionary<string, string>? components, string? target = null)
            {
                MutateUserBlob(accessTokens =>
                {
                    JsonObject original = accessTokens.Single().Value!.AsObject();
                    accessTokens.Add("seeded-" + secret, CreateClone(original, secret, components, target));
                });
            }

            public void ReplaceWithClone(string secret, IDictionary<string, string> components)
            {
                MutateUserBlob(accessTokens =>
                {
                    var original = accessTokens.Single();
                    JsonObject clone = CreateClone(original.Value!.AsObject(), secret, components, target: null);
                    accessTokens.Remove(original.Key);
                    accessTokens.Add("seeded-" + secret, clone);
                });
            }

            public void Dispose()
            {
                TokenAcquirerFactoryTesting.ResetTokenAcquirerFactoryInTest();
            }

            private void MutateUserBlob(Action<JsonObject> mutate)
            {
                Assert.NotNull(UserCacheKey);
                JsonObject cache = JsonNode.Parse(Cache.ReadJson(UserCacheKey!))!.AsObject();
                mutate(cache["AccessToken"]!.AsObject());
                Cache.WriteJson(UserCacheKey!, cache.ToJsonString());
            }

            private static JsonObject CreateClone(
                JsonObject original,
                string secret,
                IDictionary<string, string>? components,
                string? target)
            {
                JsonObject clone = JsonNode.Parse(original.ToJsonString())!.AsObject();
                clone["secret"] = secret;
                if (target != null)
                {
                    clone["target"] = target;
                }

                if (components != null)
                {
                    var ext = new JsonObject();
                    foreach (var component in components)
                    {
                        ext[component.Key] = component.Value;
                    }

                    clone["ext"] = ext;
                    clone["credential_type"] = "ATExt";
                }

                return clone;
            }

            private static Dictionary<string, string> DownstreamApiTelemetry()
            {
                // Same shape DownstreamApi adds to AcquireTokenOptions.ExtraQueryParameters.
                return new Dictionary<string, string>(DownstreamApi.CallerSDKDetails);
            }

            private static string StripScheme(string header)
            {
                const string bearer = "Bearer ";
                Assert.StartsWith(bearer, header, StringComparison.Ordinal);
                return header.Substring(bearer.Length);
            }

            private static string CreateTestJwt()
            {
                string header = Base64UrlEncoder.Encode("{\"alg\":\"HS256\",\"typ\":\"JWT\"}");
                string payload = Base64UrlEncoder.Encode("{\"iss\":\"https://login.microsoftonline.com/test-tenant-id/v2.0\"}");
                return $"{header}.{payload}.{Base64UrlEncoder.Encode("test_signature")}";
            }
        }

        /// <summary>
        /// Serves instance discovery and token responses and counts token requests.
        /// </summary>
        private sealed class CountingHttpClientFactory : IMsalHttpClientFactory
        {
            private readonly CountingHandler _handler = new();

            public int TokenRequestCount => _handler.TokenRequestCount;

            public HttpClient GetHttpClient()
            {
                var client = new HttpClient(_handler, disposeHandler: false);
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                return client;
            }

            private sealed class CountingHandler : HttpMessageHandler
            {
                private int _tokenRequestCount;

                public int TokenRequestCount => Volatile.Read(ref _tokenRequestCount);

                protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                {
                    string uri = request.RequestUri!.AbsoluteUri;
                    if (request.Method == HttpMethod.Get && uri.IndexOf("/discovery/instance", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(TestConstants.DiscoveryJsonResponse),
                        };
                    }

                    Assert.Equal(HttpMethod.Post, request.Method);
                    string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync();
                    int count = Interlocked.Increment(ref _tokenRequestCount);

                    if (body.IndexOf("grant_type=client_credentials", StringComparison.Ordinal) >= 0)
                    {
                        return MockHttpCreator.CreateClientCredentialTokenHandler("app-token-" + count).ResponseMessage;
                    }

                    return MockHttpCreator.GetLrOboTokenResponse(UserScope, "user-token-" + count, "refresh-token-" + count);
                }
            }
        }

        /// <summary>
        /// In-memory distributed cache that records written keys and allows blob injection.
        /// </summary>
        private sealed class RecordingDistributedCache : IDistributedCache
        {
            private readonly MemoryDistributedCache _inner =
                new(Options.Create(new MemoryDistributedCacheOptions()));

            private readonly ConcurrentDictionary<string, byte> _writtenKeys = new();

            public IReadOnlyCollection<string> WrittenKeys => _writtenKeys.Keys.ToList();

            public string? LastWrittenKey { get; private set; }

            public string ReadJson(string key)
            {
                byte[]? bytes = _inner.Get(key);
                Assert.NotNull(bytes);
                return Encoding.UTF8.GetString(bytes!);
            }

            public void WriteJson(string key, string json)
            {
                _inner.Set(key, Encoding.UTF8.GetBytes(json), new DistributedCacheEntryOptions());
            }

            public byte[]? Get(string key) => _inner.Get(key);

            public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => _inner.GetAsync(key, token);

            public void Refresh(string key) => _inner.Refresh(key);

            public Task RefreshAsync(string key, CancellationToken token = default) => _inner.RefreshAsync(key, token);

            public void Remove(string key) => _inner.Remove(key);

            public Task RemoveAsync(string key, CancellationToken token = default) => _inner.RemoveAsync(key, token);

            public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
            {
                Record(key);
                _inner.Set(key, value, options);
            }

            public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
            {
                Record(key);
                return _inner.SetAsync(key, value, options, token);
            }

            private void Record(string key)
            {
                _writtenKeys[key] = 0;
                LastWrittenKey = key;
            }
        }
    }
}
