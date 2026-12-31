// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public sealed partial class NativeEntrypointTests
{
    [Fact]
    public void PrefetchRequiresUsableValidationPolicies()
    {
        var previous = ConfigureValidation("""{"AzureAd":{"ManagedIdentity":{}}}""");
        using var acquisitionOnly = new PrefetchCall();
        acquisitionOnly.AssertResult(3);

        var missingClient = ConfigureValidation("""{"AzureAd":{"ManagedIdentity":{},"PrefetchOidcMetadata":true}}""", 100);
        Assert.Same(previous, missingClient);
        ConfigureValidation("""{"AzureAd":{"ClientId":"native-api","ManagedIdentity":{},"PrefetchOidcMetadata":true}}""", 5);
        using var missingAuthority = new PrefetchCall();
        missingAuthority.AssertResult(5);
    }

    [Theory]
    [InlineData("\"InboundPolicies\":[{\"Label\":\"missing-protocol\"}]")]
    [InlineData("\"Authority\":\"https://login.microsoftonline.com/organizations/v2.0\"")]
    [InlineData("\"UseDistributedOidcMetadataCache\":true")]
    public void InvalidPolicyOptionsAreReportedByStartupAndManualPrefetch(string setting)
    {
        // Arrange
        var previous = ConfigureValidation("""{"AzureAd":{"ManagedIdentity":{}}}""");

        // Act
        var current = ConfigureValidation(ValidationFixture.Configuration("\"PrefetchOidcMetadata\":true," + setting), 6);
        using var invalid = new PrefetchCall();

        // Assert
        Assert.NotSame(previous, current);
        invalid.AssertResult(6);
    }

    [Theory]
    [InlineData("\"PrefetchOidcMetadataTimeout\":\"invalid\"")]
    [InlineData("\"RequestOidcMetadataTimeout\":\"invalid\"")]
    [InlineData("\"MetadataAutomaticRefreshInterval\":\"invalid\"")]
    [InlineData("\"InboundPolicies\":[{\"Label\":\"one\",\"RequestOidcMetadataTimeout\":\"invalid\"}]")]
    public void InvalidMetadataSettingsKeepThePreviousConfiguration(string setting)
    {
        // Arrange
        var previous = ConfigureValidation("""{"AzureAd":{"ManagedIdentity":{}}}""");

        // Act
        var current = ConfigureValidation(ValidationFixture.Configuration(setting), 100);

        // Assert
        Assert.Same(previous, current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmMetadataSupportsOfflineValidationAndRepeatedPrefetch(bool warmAtStartup)
    {
        // Arrange
        using var endpoint = new MetadataEndpoint();
        using var fixture = new ValidationFixture($$"""
            {{BearerProtocol}},
            "PrefetchOidcMetadata":{{JsonSerializer.Serialize(warmAtStartup)}},
            "RequestOidcMetadataTimeout":7,
            "MetadataAutomaticRefreshInterval":"00:00:01",
            "UseDistributedOidcMetadataCache":false,
            "InboundPolicies":[{"Label":"orders"},{"Label":"reports","MetadataAutomaticRefreshInterval":"01:00:00",
                "PrefetchOidcMetadata":true,"RequestOidcMetadataTimeout":1}]
            """, endpoint: endpoint);
        Assert.Equal(NativeControlErrorCode.Success, fixture.StartupResult);
        Assert.Equal(warmAtStartup ? 6 : 0, endpoint.Total);
        Assert.Equal(TimeSpan.FromSeconds(7), fixture.Options.Backchannel.Timeout);
        Assert.Same(fixture.Options.ConfigurationManager, fixture.GetOptions(1).ConfigurationManager);

        // Act
        using var first = new PrefetchCall();
        first.AssertResult(0);
        endpoint.Offline = true;
        using var cached = new PrefetchCall(0);
        cached.AssertResult(0);
        string v1 = fixture.CreateToken("user", customize: claims =>
        {
            claims["iss"] = $"https://sts.windows.net/{ValidationFixture.Tenant}/";
            claims["ver"] = "1.0";
        });
        using var user = ValidateBearer("Bearer " + v1, asynchronous: true);
        using var app = ValidateBearer("Bearer " + fixture.CreateToken("secret-service-principal"), asynchronous: false);

        // Assert
        Assert.Equal(200, user.Status);
        Assert.Equal(200, app.Status);
        Assert.Equal(6, endpoint.Total);
        Assert.Equal(6, endpoint.Requests.Count);
        Assert.All(endpoint.Requests.Values, count => Assert.Equal(1, count));
    }

    [Fact]
    public void DifferentClientIdsUseIndependentMetadataCaches()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint();
        using var fixture = new ValidationFixture($$"""
            {{BearerProtocol}},
            "InboundPolicies":[{"Label":"one"},{"Label":"two","ClientId":"another-api"}]
            """, endpoint: endpoint);

        // Act
        using var warm = new PrefetchCall();
        warm.AssertResult(0);

        // Assert
        Assert.Equal(12, endpoint.Total);
        Assert.All(endpoint.Requests.Values, count => Assert.Equal(2, count));
    }

    [Fact]
    public void EveryAuthorityMustWarmAndPartialFailureCanBeRetried()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint { FailingHost = "login.microsoftonline.us" };
        using var fixture = new ValidationFixture($$"""
            {{BearerProtocol}},
            "InboundPolicies":[
                {"Label":"public"},
                {"Label":"other","Authority":"https://login.microsoftonline.us/organizations/v2.0",
                 "ValidTenantIds":["*"],"MetadataAutomaticRefreshInterval":"02:00:00"}
            ]
            """, endpoint: endpoint);

        // Act
        using var failed = new PrefetchCall();
        failed.AssertResult(5);
        endpoint.FailingHost = null;
        using var retry = new PrefetchCall();
        retry.AssertResult(0);

        // Assert
        Assert.Equal(1, endpoint.Requests["https://login.microsoftonline.us/common/.well-known/openid-configuration"]);
        Assert.Equal(1, endpoint.Requests[MetadataEndpoint.V2Discovery]);
        Assert.Equal(12, endpoint.Requests.Count);
    }

    [Fact]
    public void StartupWarmupFailureDoesNotPreventOnDemandRecovery()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint { Offline = true };
        using var fixture = new ValidationFixture("\"PrefetchOidcMetadata\":true", endpoint: endpoint);
        Assert.Equal(NativeControlErrorCode.MetadataRetrievalFailed, fixture.StartupResult);
        Assert.Equal(2, endpoint.Total);
        using var cold = new PrefetchCall();
        cold.AssertResult(5);
        using var unavailable = ValidateBearer("Bearer " + fixture.CreateToken("user"), asynchronous: false);
        Assert.NotEqual(200, unavailable.Status);
        Assert.Empty(unavailable.Claims);
        Assert.Null(unavailable.SubjectToken);
        endpoint.Offline = false;

        // Act
        using var result = ValidateBearer("Bearer " + fixture.CreateToken("user"), asynchronous: true);

        // Assert
        Assert.Equal(200, result.Status);
        Assert.Contains(MetadataEndpoint.V2Discovery, endpoint.Requests.Keys);
    }

    [Fact]
    public void StartupReportsAnActiveHttpFailureEvenAfterPrefetchCancellation()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint();
        endpoint.Pause();
        try
        {
            // Act
            using var fixture = new ValidationFixture("""
                "PrefetchOidcMetadata":true,"PrefetchOidcMetadataTimeout":0,"RequestOidcMetadataTimeout":2
                """, endpoint: endpoint);

            // Assert
            Assert.Equal(NativeControlErrorCode.MetadataRetrievalFailed, fixture.StartupResult);
            Assert.True(endpoint.Started.IsSet);
            Assert.Equal(1, endpoint.Total);
            endpoint.Resume();
            using var retry = new PrefetchCall();
            retry.AssertResult(0);
            Assert.Equal(7, endpoint.Total);
        }
        finally
        {
            endpoint.Resume();
        }
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(HttpStatusCode.RequestTimeout, 0)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 0)]
    [InlineData(HttpStatusCode.NotFound, 5)]
    public void MetadataRetrievalRetriesOnlyTransientFailures(HttpStatusCode? firstStatus, int expectedCode)
    {
        // Arrange
        using var endpoint = new MetadataEndpoint
        {
            FirstResponse = () => firstStatus.HasValue
                ? new HttpResponseMessage(firstStatus.Value)
                : throw new HttpRequestException("Connection closed."),
        };
        using var fixture = new ValidationFixture(endpoint: endpoint);

        // Act
        using var call = new PrefetchCall();

        // Assert
        call.AssertResult(expectedCode);
        Assert.Equal(expectedCode == 0 ? 2 : 1, endpoint.Requests[MetadataEndpoint.V2Discovery]);
    }

    [Fact]
    public void MetadataRetrievalRequiresHttpsForSigningKeys()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint
        {
            FirstResponse = () => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"issuer":"https://issuer.example","jwks_uri":"http://issuer.example/keys"}"""),
            },
        };
        using var fixture = new ValidationFixture(endpoint: endpoint);

        // Act
        using var call = new PrefetchCall();

        // Assert
        call.AssertResult(5);
        Assert.Equal(1, endpoint.Total);
    }

    [Fact]
    public void ConcurrentPrefetchSharesDiscoveryAcrossReconfiguration()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint();
        endpoint.Pause();
        using var fixture = new ValidationFixture(endpoint: endpoint);
        using var first = new PrefetchCall();
        using var second = new PrefetchCall();
        try
        {
            Assert.True(endpoint.Started.Wait(TimeSpan.FromSeconds(10)));
            Assert.False(first.Completed);
            Assert.False(second.Completed);
            ConfigureValidation("""{"AzureAd":{"ManagedIdentity":{}}}""");
            using var current = new PrefetchCall();
            current.AssertResult(3);
            Assert.True(fixture.Environment.TryRetain());
            fixture.Environment.Release();
        }
        finally
        {
            endpoint.Resume();
        }

        // Assert
        first.AssertResult(0);
        second.AssertResult(0);
        Assert.Equal(6, endpoint.Total);
        Assert.False(fixture.Environment.TryRetain());
    }

    [Fact]
    public void CanceledPrefetchRetainsRetiredEnvironmentUntilDiscoveryCompletes()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint();
        endpoint.Pause();
        using var fixture = new ValidationFixture(endpoint: endpoint);
        using var call = new PrefetchCall(1);
        try
        {
            Assert.True(endpoint.Started.Wait(TimeSpan.FromSeconds(10)));
            using var waiter = new PrefetchCall(1);
            ConfigureValidation("""{"AzureAd":{"ManagedIdentity":{}}}""");

            // Act
            waiter.AssertResult(4);
            Assert.False(call.Completed);
            Assert.True(fixture.Environment.TryRetain());
            fixture.Environment.Release();
        }
        finally
        {
            endpoint.Resume();
        }

        // Assert
        call.AssertResult(4);
        Assert.False(fixture.Environment.TryRetain());
        Assert.Equal(2, endpoint.Total);
    }

    [Theory]
    [InlineData("https://login.microsoftonline.com/organizations/v2.0/", "https://login.microsoftonline.com/common")]
    [InlineData("https://login.example.test/custom/tenant/", "https://login.example.test/custom/tenant")]
    public void PrefetchWarmsTheIssuerUsedByVersionOneTokens(string authority, string expectedV1)
    {
        // Arrange
        using var endpoint = new MetadataEndpoint();
        using var fixture = new ValidationFixture($$"""
            {{BearerProtocol}},
            "InboundPolicies":[{"Label":"app","Authority":"{{authority}}","ValidTenantIds":["*"]}]
            """, endpoint: endpoint);
        using var warm = new PrefetchCall();
        warm.AssertResult(0);
        endpoint.Offline = true;

        // Act
        string token = fixture.CreateToken("user", customize: claims =>
        {
            claims["iss"] = $"https://sts.windows.net/{ValidationFixture.Tenant}/";
            claims["ver"] = "1.0";
        });
        using var result = ValidateBearer("Bearer " + token, asynchronous: false);

        // Assert
        Assert.Equal(200, result.Status);
        Assert.Equal(1, endpoint.Requests[expectedV1 + "/.well-known/openid-configuration"]);
        Assert.Equal(1, endpoint.Requests[expectedV1 + "/v1.1/.well-known/openid-configuration"]);
        Assert.Equal(6, endpoint.Total);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/v1.1")]
    [InlineData("/v2.0")]
    public void PrefetchRejectsEmptySigningKeysAtTheConfiguredAuthorityAndAllowsRetry(string version)
    {
        // Arrange
        string authority = $"https://login.microsoftonline.com/{ValidationFixture.Tenant}{version}";
        using var endpoint = new MetadataEndpoint { EmptyKeys = true };
        using var fixture = new ValidationFixture($"\"Authority\":\"{authority}\"", endpoint: endpoint);

        // Act
        using var failed = new PrefetchCall();
        failed.AssertResult(5);

        // Assert
        Assert.Equal(2, endpoint.Total);
        Assert.Equal(1, endpoint.Requests[authority + "/keys"]);
        endpoint.EmptyKeys = false;
        using var retry = new PrefetchCall();
        retry.AssertResult(0);
        endpoint.Offline = true;
        using var accepted = ValidateBearer("Bearer " + fixture.CreateToken("user"), asynchronous: false);
        Assert.Equal(200, accepted.Status);
        Assert.Equal(8, endpoint.Total);
    }

    [Fact]
    public void HttpRequestTimeoutFailsRetrievalBeforeThePrefetchDeadline()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint();
        endpoint.Pause();
        using var fixture = new ValidationFixture("\"RequestOidcMetadataTimeout\":1", endpoint: endpoint);
        try
        {
            // Act
            using var call = new PrefetchCall();
            call.AssertResult(5);
        }
        finally
        {
            endpoint.Resume();
        }

        // Assert
        using var retry = new PrefetchCall();
        retry.AssertResult(0);
        Assert.Equal(2, endpoint.Requests[MetadataEndpoint.V2Discovery]);
    }

    [Fact]
    public void OnDemandValidationCancelsSlowSigningKeyRequestsAndRecovers()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint();
        using var fixture = new ValidationFixture("\"RequestOidcMetadataTimeout\":1", endpoint: endpoint);
        string token = "Bearer " + fixture.CreateToken("user");
        endpoint.Pause(keysOnly: true);
        try
        {
            // Act
            using var failed = ValidateBearer(token, asynchronous: false);

            // Assert
            Assert.True(endpoint.RequestCanceled);
            Assert.NotEqual(200, failed.Status);
            Assert.Null(failed.SubjectToken);
            Assert.Empty(failed.Claims);
        }
        finally
        {
            endpoint.Resume();
        }

        using var recovered = ValidateBearer(token, asynchronous: true);
        Assert.Equal(200, recovered.Status);
    }

    [Fact]
    public void TimeoutBoundsTheCallerWithoutCancelingSharedDiscovery()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint();
        using var fixture = new ValidationFixture(endpoint: endpoint);
        using var zero = new PrefetchCall(0);
        zero.AssertResult(4);
        using var oversized = new PrefetchCall(uint.MaxValue);
        oversized.AssertResult(6);
        Assert.Equal(0, endpoint.Total);
        endpoint.Pause();
        using var longWait = new PrefetchCall();
        try
        {
            Assert.True(endpoint.Started.Wait(TimeSpan.FromSeconds(10)));
            using var shortWait = new PrefetchCall(1);
            shortWait.AssertResult(4);
            Assert.False(longWait.Completed);
        }
        finally
        {
            endpoint.Resume();
        }

        // Assert
        longWait.AssertResult(0);
        Assert.Equal(6, endpoint.Total);
    }

    [Fact]
    public async Task UnknownKeyRefreshIsCoalescedAndThrottledAcrossRolloverAsync()
    {
        // Arrange
        using var endpoint = new MetadataEndpoint();
        using var fixture = new ValidationFixture(endpoint: endpoint);
        using var warm = new PrefetchCall();
        warm.AssertResult(0);
        using var rsa = RSA.Create(2048);
        var rotated = new RsaSecurityKey(rsa) { KeyId = "next-key" };
        endpoint.Publish(rotated);
        string token = "Bearer " + fixture.CreateToken("user", signingKey: rotated);
        endpoint.Pause();

        // Act
        try
        {
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            {
                using var unknown = ValidateBearer(token, asynchronous: true);
                Assert.Equal(401, unknown.Status);
                Assert.Contains(unknown.Errors, error => error.Code == NativeErrorCode.MissingSigningToken);
            })));
            Assert.True(endpoint.Started.Wait(TimeSpan.FromSeconds(10)));
        }
        finally
        {
            endpoint.Resume();
        }

        var manager = fixture.Options.ConfigurationManager!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!(await manager.GetConfigurationAsync(timeout.Token)).SigningKeys.Any(key => key.KeyId == rotated.KeyId))
        {
            await Task.Delay(10, timeout.Token);
        }

        // Assert
        endpoint.Offline = true;
        using var accepted = ValidateBearer(token, asynchronous: false);
        Assert.Equal(200, accepted.Status);
        using var rejected = ValidateBearer("Bearer " + fixture.CreateToken("user", "unknown-key"), asynchronous: true);
        Assert.Equal(401, rejected.Status);
        Assert.Equal(2, endpoint.Requests[MetadataEndpoint.V2Discovery]);
        Assert.Equal(8, endpoint.Total);
    }

    private sealed class MetadataEndpoint : HttpMessageHandler
    {
        internal const string V2Discovery = "https://login.microsoftonline.com/" + ValidationFixture.Tenant + "/v2.0/.well-known/openid-configuration";
        private TaskCompletionSource? _gate;
        private bool _keysOnly;
        internal bool RequestCanceled { get; private set; }
        private string _keys = string.Empty;
        internal ConcurrentDictionary<string, int> Requests { get; } = new();
        internal ManualResetEventSlim Started { get; } = new();
        internal Func<HttpResponseMessage>? FirstResponse { get; init; }
        internal bool Offline { get; set; }
        internal bool EmptyKeys { get; set; }
        internal string? FailingHost { get; set; }
        internal int Total => Requests.Values.Sum();

        internal void Publish(RsaSecurityKey key)
        {
            RSAParameters parameters = key.Rsa.ExportParameters(false);
            _keys = JsonSerializer.Serialize(new
            {
                keys = new[] { new { kty = "RSA", kid = key.KeyId, e = Base64UrlEncoder.Encode(parameters.Exponent!), n = Base64UrlEncoder.Encode(parameters.Modulus!) } },
            });
        }

        internal void Pause(bool keysOnly = false)
        {
            Started.Reset();
            _keysOnly = keysOnly;
            _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        internal void Resume() => _gate?.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri uri = request.RequestUri!;
            int attempt = Requests.AddOrUpdate(uri.AbsoluteUri, 1, (_, count) => count + 1);
            Started.Set();
            if (attempt == 1 && uri.AbsoluteUri == V2Discovery && FirstResponse is not null)
            {
                return FirstResponse();
            }

            if (_gate is not null && (!_keysOnly || uri.AbsolutePath.EndsWith("/keys", StringComparison.Ordinal)))
            {
                try
                {
                    await _gate.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    RequestCanceled = true;
                    throw;
                }
            }

            if (Offline || uri.Host == FailingHost)
            {
                throw new HttpRequestException("Synthetic offline endpoint; private diagnostic");
            }

            string json = EmptyKeys ? """{"keys":[]}""" : _keys;
            const string discovery = "/.well-known/openid-configuration";
            if (uri.AbsoluteUri.EndsWith(discovery, StringComparison.Ordinal))
            {
                string authority = uri.AbsoluteUri[..^discovery.Length];
                string issuer = authority.EndsWith("/v2.0", StringComparison.Ordinal)
                    ? authority : $"https://sts.windows.net/{ValidationFixture.Tenant}/";
                json = JsonSerializer.Serialize(new { issuer, jwks_uri = authority + "/keys" });
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Started.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed unsafe class PrefetchCall : IDisposable
    {
        private readonly ManualResetEventSlim _ready = new();
        private readonly GCHandle _handle;
        private NativeControlResult* _result;
        private int _count;

        internal PrefetchCall(uint timeout = 30)
        {
            _handle = GCHandle.Alloc(this);
            delegate* unmanaged<uint, delegate* unmanaged<NativeControlResult*, void*, void>, void*, void> prefetch =
                &Entrypoint.IdWebPrefetchOpenIdConfigurationAsync;
            prefetch(timeout, &Complete, (void*)GCHandle.ToIntPtr(_handle));
        }

        internal bool Completed => _ready.IsSet;
        internal int Count => Volatile.Read(ref _count);

        [UnmanagedCallersOnly]
        private static void Complete(NativeControlResult* result, void* context)
        {
            var call = (PrefetchCall)GCHandle.FromIntPtr((IntPtr)context).Target!;
            call._result = result;
            Interlocked.Increment(ref call._count);
            call._ready.Set();
        }

        internal void AssertResult(int expected)
        {
            Assert.True(_ready.Wait(TimeSpan.FromSeconds(10)));
            Assert.Equal(1, Count);
            Assert.True(_result is not null);
            Assert.Equal(expected, _result->ErrorCode);
            string? description = Marshal.PtrToStringUTF8((IntPtr)_result->ErrorDescription);
            if (expected == 0)
            {
                Assert.Null(description);
            }
            else
            {
                Assert.False(string.IsNullOrEmpty(description));
                Assert.DoesNotContain("private diagnostic", description, StringComparison.Ordinal);
            }
        }

        public void Dispose()
        {
            Assert.True(_ready.Wait(TimeSpan.FromSeconds(10)));
            delegate* unmanaged<NativeControlResult*, void> free = &Entrypoint.IdWebFreeControlResult;
            free(_result);
            _handle.Free();
            _ready.Dispose();
        }
    }
}
