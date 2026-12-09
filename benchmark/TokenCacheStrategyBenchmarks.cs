// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web;
using Microsoft.Identity.Web.TokenCacheProviders;
using Microsoft.Identity.Web.TokenCacheProviders.InMemory;

namespace Benchmarks;

/// <summary>
/// Compares app-token caching strategies using IdWeb acquisition, with synthetic HTTP responses.
/// </summary>
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class TokenCacheStrategyBenchmarks
{
    private const string ClientId = "33333333-3333-3333-3333-333333333333";
    private const string HitScope = "api://resource-0/.default";
    private static readonly string[] s_tenants =
    [
        "11111111-1111-1111-1111-111111111111",
        "22222222-2222-2222-2222-222222222222",
    ];
    private static readonly string s_cachedToken = new('x', 3000);
    private static readonly string s_refreshedToken = new('y', 3000);
    private readonly TokenEndpoint _endpoint = new();
    private readonly JsonCacheProvider _json = new();
    private readonly SnapshotCacheProvider _snapshots = new();
    private readonly ConcurrentDictionary<(string Tenant, string Scope), AuthenticationResult> _external = new();
    private readonly Dictionary<(string Tenant, string Scope), AuthenticationResult> _warmTokens = [];
    private readonly Dictionary<(string Tenant, string Scope), AuthenticationResult> _expiredTokens = [];
    private Dictionary<string, byte[]> _warmJson = [];
    private readonly Dictionary<string, byte[]> _expiredJson = [];
    private readonly Dictionary<string, TokenCacheSnapshot> _warmSnapshots = [];
    private readonly Dictionary<string, TokenCacheSnapshot> _expiredSnapshots = [];
    private AcquisitionServices _jsonServices = null!;
    private AcquisitionServices _snapshotServices = null!;
    private AcquisitionServices _externalServices = null!;
    private string _missScope = null!;
    private int _next;
    private int _requestsBeforeIteration;

    /// <summary>Number of app tokens in each client/tenant partition.</summary>
    [Params(1, 10, 100)]
    public int TokensPerPartition { get; set; }

    internal static async Task ValidateAllAsync()
    {
        foreach (int tokens in new[] { 1, 10, 100 })
        {
            var benchmark = new TokenCacheStrategyBenchmarks { TokensPerPartition = tokens };
            try
            {
                // Arrange: setup checks both tenants, persistence after every call, and a second hit pass.
                await benchmark.SetupAsync();
                foreach (var scenario in new[]
                {
                    (Operation: (Func<Task<AuthenticationResult>>)benchmark.JsonCacheMissAsync, Reset: (Action)benchmark.ResetCacheMiss),
                    (Operation: (Func<Task<AuthenticationResult>>)benchmark.SnapshotCacheMissAsync, Reset: (Action)benchmark.ResetCacheMiss),
                    (Operation: (Func<Task<AuthenticationResult>>)benchmark.ExternalCacheMissAsync, Reset: (Action)benchmark.ResetCacheMiss),
                    (Operation: (Func<Task<AuthenticationResult>>)benchmark.JsonExpiredRefreshAsync, Reset: (Action)benchmark.ResetExpiredCache),
                    (Operation: (Func<Task<AuthenticationResult>>)benchmark.SnapshotExpiredRefreshAsync, Reset: (Action)benchmark.ResetExpiredCache),
                    (Operation: (Func<Task<AuthenticationResult>>)benchmark.ExternalExpiredRefreshAsync, Reset: (Action)benchmark.ResetExpiredCache),
                })
                {
                    // Act: exercise iteration reset twice so repeated iterations cannot become warm hits.
                    for (int iteration = 0; iteration < 2; iteration++)
                    {
                        scenario.Reset();
                        AuthenticationResult result = await scenario.Operation();

                        // Assert
                        benchmark.VerifyRefillIteration();
                        if (result.AccessToken != s_refreshedToken)
                        {
                            throw new InvalidOperationException("The cold iteration did not replace the seeded token.");
                        }
                    }
                }
                Console.WriteLine(FormattableString.Invariant($"PASS all three IdWeb caching strategies, three scenarios, two tenants, {tokens} tokens/partition."));
            }
            finally
            {
                benchmark.Cleanup();
            }
        }
    }

    /// <summary>Builds and validates IdWeb services and cache fixtures outside measurement.</summary>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(TokensPerPartition);
        _missScope = $"api://resource-{TokensPerPartition}/.default";
        _jsonServices = CreateServices(_json);
        _snapshotServices = CreateServices(_snapshots);
        _externalServices = CreateServices(new DisabledCacheProvider());

        foreach (string tenant in s_tenants)
        {
            for (int i = 0; i < TokensPerPartition; i++)
            {
                string scope = $"api://resource-{i}/.default";
                AuthenticationResult result = await _jsonServices.AcquireAsync(tenant, scope);
                _warmTokens.Add((tenant, scope), result);
                _expiredTokens.Add((tenant, scope), i == 0
                    ? new AuthenticationResult(s_cachedToken, false, null, DateTimeOffset.UnixEpoch,
                        DateTimeOffset.UnixEpoch, tenant, null, null, [scope], Guid.Empty)
                    : result);
            }
        }

        _warmJson = _json.Entries.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        if (_warmJson.Count != s_tenants.Length)
        {
            throw new InvalidOperationException("The fixture must contain one MSAL partition per tenant, not per resource.");
        }

        // This cache only converts fixtures; measured acquisitions always go through IdWeb.
        ITokenCache cache = ConfidentialClientApplicationBuilder.Create(ClientId).Build().AppTokenCache;
        var serializer = (ITokenCacheSerializer)cache;
        var snapshotProvider = (ITokenCacheSnapshotProvider)cache;
        foreach (var pair in _warmJson)
        {
            serializer.DeserializeMsalV3(pair.Value, shouldClearExistingCache: true);
            _warmSnapshots.Add(pair.Key, snapshotProvider.CreateSnapshot());
            JsonNode expired = JsonNode.Parse(pair.Value)!;
            foreach (JsonNode token in expired["AccessToken"]!.AsObject().Select(entry => entry.Value!))
            {
                if (token["target"]!.GetValue<string>() == HitScope)
                {
                    token["expires_on"] = "0";
                    token["extended_expires_on"] = "0";
                }
            }

            byte[] bytes = Encoding.UTF8.GetBytes(expired.ToJsonString());
            _expiredJson.Add(pair.Key, bytes);
            serializer.DeserializeMsalV3(bytes, shouldClearExistingCache: true);
            _expiredSnapshots.Add(pair.Key, snapshotProvider.CreateSnapshot());
        }

        _endpoint.UseRefreshedToken();
        await ValidateStrategiesAsync();
        ResetWarmCache();
    }

    /// <summary>Resets absent-scope fixtures before each single-invocation iteration.</summary>
    [IterationSetup(Targets = new[] { nameof(JsonCacheMissAsync), nameof(SnapshotCacheMissAsync), nameof(ExternalCacheMissAsync) })]
    public void ResetCacheMiss()
    {
        ResetWarmCache();
        _requestsBeforeIteration = _endpoint.RequestCount;
    }

    /// <summary>Resets expired fixtures before each single-invocation iteration.</summary>
    [IterationSetup(Targets = new[] { nameof(JsonExpiredRefreshAsync), nameof(SnapshotExpiredRefreshAsync), nameof(ExternalExpiredRefreshAsync) })]
    public void ResetExpiredCache()
    {
        ResetStores(_expiredJson, _expiredSnapshots, _expiredTokens);
        _requestsBeforeIteration = _endpoint.RequestCount;
    }

    /// <summary>Prevents misses and refreshes from silently becoming warm-hit measurements.</summary>
    [IterationCleanup(Targets = new[]
    {
        nameof(JsonCacheMissAsync), nameof(SnapshotCacheMissAsync), nameof(ExternalCacheMissAsync),
        nameof(JsonExpiredRefreshAsync), nameof(SnapshotExpiredRefreshAsync), nameof(ExternalExpiredRefreshAsync),
    })]
    public void VerifyRefillIteration()
    {
        if (_endpoint.RequestCount - _requestsBeforeIteration != 1)
        {
            throw new InvalidOperationException("Each miss/refresh iteration must perform exactly one mocked token request.");
        }
    }

    /// <summary>Measures an IdWeb cache hit using the built-in JSON memory-cache provider.</summary>
    [Benchmark(Baseline = true), BenchmarkCategory("WarmHit")]
    public Task<AuthenticationResult> JsonWarmHitAsync() => AcquireAsync(_jsonServices, HitScope);

    /// <summary>Measures an IdWeb cache hit using snapshot callbacks.</summary>
    [Benchmark, BenchmarkCategory("WarmHit")]
    public Task<AuthenticationResult> SnapshotWarmHitAsync() => AcquireAsync(_snapshotServices, HitScope);

    /// <summary>Measures an external cache hit without invoking IdWeb or MSAL.</summary>
    [Benchmark, BenchmarkCategory("WarmHit")]
    public Task<AuthenticationResult> ExternalWarmHitAsync() => AcquireExternalAsync(HitScope);

    /// <summary>Measures an absent scope through IdWeb with JSON persistence.</summary>
    [Benchmark(Baseline = true), BenchmarkCategory("CacheMiss")]
    public Task<AuthenticationResult> JsonCacheMissAsync() => AcquireAsync(_jsonServices, _missScope);

    /// <summary>Measures an absent scope through IdWeb with snapshot persistence.</summary>
    [Benchmark, BenchmarkCategory("CacheMiss")]
    public Task<AuthenticationResult> SnapshotCacheMissAsync() => AcquireAsync(_snapshotServices, _missScope);

    /// <summary>Measures an external miss that invokes IdWeb and stores the result.</summary>
    [Benchmark, BenchmarkCategory("CacheMiss")]
    public Task<AuthenticationResult> ExternalCacheMissAsync() => AcquireExternalAsync(_missScope);

    /// <summary>Measures an expired app token reacquired through IdWeb with JSON persistence.</summary>
    [Benchmark(Baseline = true), BenchmarkCategory("ExpiredRefresh")]
    public Task<AuthenticationResult> JsonExpiredRefreshAsync() => AcquireAsync(_jsonServices, HitScope);

    /// <summary>Measures an expired app token reacquired through IdWeb with snapshot persistence.</summary>
    [Benchmark, BenchmarkCategory("ExpiredRefresh")]
    public Task<AuthenticationResult> SnapshotExpiredRefreshAsync() => AcquireAsync(_snapshotServices, HitScope);

    /// <summary>Measures an expired external token reacquired through IdWeb.</summary>
    [Benchmark, BenchmarkCategory("ExpiredRefresh")]
    public Task<AuthenticationResult> ExternalExpiredRefreshAsync() => AcquireExternalAsync(HitScope);

    /// <summary>Disposes the benchmark's services and synthetic HTTP transport.</summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        _jsonServices?.Dispose();
        _snapshotServices?.Dispose();
        _externalServices?.Dispose();
        _json.Dispose();
        _endpoint.Dispose();
    }

    private Task<AuthenticationResult> AcquireAsync(AcquisitionServices services, string scope) =>
        services.AcquireAsync(s_tenants[_next++ & 1], scope);

    private async Task<AuthenticationResult> AcquireExternalAsync(string scope)
    {
        string tenant = s_tenants[_next++ & 1];
        var key = (tenant, scope);
        if (_external.TryGetValue(key, out AuthenticationResult? cached)
            && cached.ExpiresOn > DateTimeOffset.UtcNow.AddMinutes(5))
        {
            return cached;
        }

        AuthenticationResult result = await _externalServices.AcquireAsync(tenant, scope);
        _external[key] = result;
        return result;
    }

    private AcquisitionServices CreateServices(IMsalTokenCacheProvider cacheProvider)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTokenAcquisition(isTokenAcquisitionSingleton: true);
        services.AddSingleton(cacheProvider);
        services.AddSingleton<IHttpClientFactory>(_endpoint);
        services.Configure<MicrosoftIdentityApplicationOptions>(options =>
        {
            options.Instance = "https://login.microsoftonline.com/";
            options.TenantId = s_tenants[0];
            options.ClientId = ClientId;
            options.ClientCredentials =
            [
                new CredentialDescription
                {
                    SourceType = CredentialSource.ClientSecret,
                    ClientSecret = "synthetic-benchmark-placeholder",
                },
            ];
        });
        return new AcquisitionServices(services);
    }

    private void ResetWarmCache() => ResetStores(_warmJson, _warmSnapshots, _warmTokens);

    private void ResetStores(
        Dictionary<string, byte[]> json,
        Dictionary<string, TokenCacheSnapshot> snapshots,
        Dictionary<(string Tenant, string Scope), AuthenticationResult> tokens)
    {
        _json.Reset(json);
        _snapshots.Entries.Clear();
        _external.Clear();
        foreach (var pair in snapshots)
        {
            _snapshots.Entries[pair.Key] = pair.Value;
        }
        foreach (var pair in tokens)
        {
            _external[pair.Key] = pair.Value;
        }
        _next = 0;
    }

    private async Task ValidateStrategiesAsync()
    {
        ResetWarmCache();
        await ValidateOperationAsync(JsonWarmHitAsync, HitScope, false, _jsonServices, "Json");
        await ValidateOperationAsync(SnapshotWarmHitAsync, HitScope, false, _snapshotServices, "Snapshot");
        await ValidateOperationAsync(ExternalWarmHitAsync, HitScope, false, _externalServices, "External");
        ResetCacheMiss();
        await ValidateOperationAsync(JsonCacheMissAsync, _missScope, true, _jsonServices, "Json");
        await ValidateOperationAsync(SnapshotCacheMissAsync, _missScope, true, _snapshotServices, "Snapshot");
        await ValidateOperationAsync(ExternalCacheMissAsync, _missScope, true, _externalServices, "External");
        ResetExpiredCache();
        await ValidateOperationAsync(JsonExpiredRefreshAsync, HitScope, true, _jsonServices, "Json");
        await ValidateOperationAsync(SnapshotExpiredRefreshAsync, HitScope, true, _snapshotServices, "Snapshot");
        await ValidateOperationAsync(ExternalExpiredRefreshAsync, HitScope, true, _externalServices, "External");
    }

    private async Task ValidateOperationAsync(
        Func<Task<AuthenticationResult>> operation, string scope, bool expectNetwork,
        AcquisitionServices services, string strategy)
    {
        int requestsBefore = _endpoint.RequestCount;
        int callsBefore = services.MsalCalls;
        int writesBefore = _json.Writes + _snapshots.Writes;
        _next = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int tenant = 0; tenant < s_tenants.Length; tenant++)
            {
                AuthenticationResult result = await operation();
                string expectedToken = expectNetwork ? s_refreshedToken : s_cachedToken;
                int expectedRequests = expectNetwork ? (pass == 0 ? tenant + 1 : s_tenants.Length) : 0;
                int expectedCalls = strategy == "External" ? expectedRequests : pass * s_tenants.Length + tenant + 1;
                if (result.AccessToken != expectedToken || result.TenantId != s_tenants[tenant]
                    || !result.Scopes.SequenceEqual([scope]) || result.ExpiresOn <= DateTimeOffset.UtcNow.AddMinutes(5)
                    || _endpoint.RequestCount - requestsBefore != expectedRequests
                    || services.MsalCalls - callsBefore != expectedCalls
                    || _json.Writes + _snapshots.Writes - writesBefore != (strategy == "External" ? 0 : expectedRequests))
                {
                    throw new InvalidOperationException($"Unexpected {strategy} hit, HTTP, IdWeb/MSAL, or persistence behavior.");
                }

                if (strategy == "External")
                {
                    if (!_external.TryGetValue((s_tenants[tenant], scope), out AuthenticationResult? stored)
                        || stored.AccessToken != expectedToken || stored.ExpiresOn != result.ExpiresOn)
                    {
                        throw new InvalidOperationException("The external result was not persisted.");
                    }
                }
                else
                {
                    IEnumerable<byte[]> partitions = strategy == "Json"
                        ? _json.Entries.Values
                        : _snapshots.Entries.Values.Select(snapshot => snapshot.SerializeMsalV3());
                    JsonNode token = partitions.Select(bytes => JsonNode.Parse(bytes)!)
                        .SelectMany(partition => partition["AccessToken"]!.AsObject().Select(pair => pair.Value!))
                        .Single(item => item["realm"]!.GetValue<string>() == s_tenants[tenant]
                            && item["target"]!.GetValue<string>() == scope);
                    if (token["secret"]!.GetValue<string>() != expectedToken
                        || long.Parse(token["expires_on"]!.GetValue<string>(), CultureInfo.InvariantCulture)
                            <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    {
                        throw new InvalidOperationException("The acquired token was not persisted in the selected partition.");
                    }
                }
            }
        }
    }

    private sealed class AcquisitionServices : IDisposable
    {
        private readonly ServiceProvider _services;
        private readonly ITokenAcquisition _acquisition;

        public AcquisitionServices(ServiceCollection services)
        {
            services.Configure<TokenAcquisitionExtensionOptions>(options =>
                options.OnBeforeTokenAcquisitionForApp += (_, _) => MsalCalls++);
            _services = services.BuildServiceProvider();
            _acquisition = _services.GetRequiredService<ITokenAcquisition>();
        }

        public int MsalCalls { get; private set; }

        public Task<AuthenticationResult> AcquireAsync(string tenant, string scope) =>
            _acquisition.GetAuthenticationResultForAppAsync(scope, tenant: tenant);

        public void Dispose() => _services.Dispose();
    }

    private sealed class JsonCacheProvider : MsalMemoryTokenCacheProvider, IDisposable
    {
        private readonly MemoryCache _cache;
        private readonly HashSet<string> _keys = new(StringComparer.Ordinal);

        public JsonCacheProvider() : this(new MemoryCache(new MemoryCacheOptions()))
        {
        }

        private JsonCacheProvider(MemoryCache cache) : base(cache, Options.Create(new MsalMemoryTokenCacheOptions()))
        {
            _cache = cache;
        }

        public Dictionary<string, byte[]> Entries => _keys
            .ToDictionary(key => key, key => _cache.Get<byte[]>(key)!, StringComparer.Ordinal);
        public int Writes { get; private set; }

        protected override async Task WriteCacheBytesAsync(string cacheKey, byte[] bytes, CacheSerializerHints hints)
        {
            await base.WriteCacheBytesAsync(cacheKey, bytes, hints);
            _keys.Add(cacheKey);
            Writes++;
        }

        public void Reset(Dictionary<string, byte[]> entries)
        {
            _cache.Clear();
            _keys.Clear();
            foreach (var pair in entries)
            {
                _cache.Set(pair.Key, pair.Value);
                _keys.Add(pair.Key);
            }
        }

        public void Dispose() => _cache.Dispose();
    }

    private sealed class SnapshotCacheProvider : IMsalTokenCacheProvider
    {
        public ConcurrentDictionary<string, TokenCacheSnapshot> Entries { get; } = new(StringComparer.Ordinal);
        public int Writes { get; private set; }

        public void Initialize(ITokenCache tokenCache)
        {
            tokenCache.SetBeforeAccessAsync(args =>
            {
                ((ITokenCacheSnapshotProvider)args.TokenCache).RestoreSnapshot(Entries[args.SuggestedCacheKey]);
                return Task.CompletedTask;
            });
            tokenCache.SetAfterAccessAsync(args =>
            {
                if (args.HasStateChanged)
                {
                    Entries[args.SuggestedCacheKey] = ((ITokenCacheSnapshotProvider)args.TokenCache).CreateSnapshot();
                    Writes++;
                }
                return Task.CompletedTask;
            });
        }

        public Task InitializeAsync(ITokenCache tokenCache)
        {
            Initialize(tokenCache);
            return Task.CompletedTask;
        }

        public Task ClearAsync(string homeAccountId) =>
            throw new NotSupportedException("This fixture only supports application tokens.");
    }

    private sealed class DisabledCacheProvider : IMsalTokenCacheProvider
    {
        public void Initialize(ITokenCache tokenCache) => tokenCache.SetCacheOptions(CacheOptions.DisableInternalCacheOptions);

        public Task InitializeAsync(ITokenCache tokenCache)
        {
            Initialize(tokenCache);
            return Task.CompletedTask;
        }

        public Task ClearAsync(string homeAccountId) =>
            throw new NotSupportedException("This fixture only supports application tokens.");
    }

    private sealed class TokenEndpoint : HttpMessageHandler, IHttpClientFactory
    {
        private readonly HttpClient _client;
        private string _response = CreateResponse(s_cachedToken);

        public TokenEndpoint() => _client = new HttpClient(this, disposeHandler: false);
        public int RequestCount { get; private set; }
        public HttpClient CreateClient(string name) => _client;
        public void UseRefreshedToken() => _response = CreateResponse(s_refreshedToken);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.Method != HttpMethod.Post || request.RequestUri is null
                || request.RequestUri.Host != "login.microsoftonline.com"
                || !s_tenants.Any(tenant => request.RequestUri.AbsolutePath == $"/{tenant}/oauth2/v2.0/token"))
            {
                throw new InvalidOperationException("Only the synthetic benchmark token endpoint may be called.");
            }

            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_response, Encoding.UTF8, "application/json"),
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _client.Dispose();
            }
            base.Dispose(disposing);
        }

        private static string CreateResponse(string token) =>
            JsonSerializer.Serialize(new { access_token = token, token_type = "Bearer", expires_in = 86400 });
    }
}
