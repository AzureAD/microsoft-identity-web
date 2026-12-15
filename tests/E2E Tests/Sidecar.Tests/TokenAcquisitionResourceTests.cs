// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web.Sidecar;
using Microsoft.Identity.Web.Sidecar.Configuration;
using Microsoft.Identity.Web.TokenCacheProviders.InMemory;
using Moq;
using Xunit;

namespace Sidecar.Tests;

public class TokenAcquisitionResourceTests(SidecarApiFactory factory) : IClassFixture<SidecarApiFactory>
{
    [Fact]
    public async Task TokenCache_UniquePartitionsRemainBounded_AndFrameworkCacheIsUnaffected()
    {
        // Arrange
        using var application = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Sidecar:TokenCacheSizeLimitBytes"] = "1024" })));
        var cache = application.Services.GetRequiredService<SidecarTokenCache>();
        var writer = new TokenCacheWriter(cache,
            application.Services.GetRequiredService<IOptions<MsalMemoryTokenCacheOptions>>());

        // Act
        for (int i = 0; i < 64; i++)
            await writer.WriteAsync("fixed", new byte[256]);
        Assert.Equal(1, cache.Count);
        for (int i = 0; i < 128; i++)
            await writer.WriteAsync($"session-{i}", new byte[256]);

        // Assert
        Assert.InRange(cache.Count, 0, 4);
        var frameworkCache = application.Services.GetRequiredService<IMemoryCache>();
        Assert.NotSame(cache, frameworkCache);
        frameworkCache.Set("framework-entry-without-size", "value");
        Assert.Equal("value", frameworkCache.Get<string>("framework-entry-without-size"));
    }

    [Fact]
    public async Task TokenCache_ConfiguredExpirationStillApplies()
    {
        // Arrange
        using var application = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Configure<MsalMemoryTokenCacheOptions>(options =>
                options.AbsoluteExpirationRelativeToNow = TimeSpan.FromMilliseconds(20))));
        var cache = application.Services.GetRequiredService<SidecarTokenCache>();
        var writer = new TokenCacheWriter(cache,
            application.Services.GetRequiredService<IOptions<MsalMemoryTokenCacheOptions>>());

        // Act
        await writer.WriteAsync("expired-session", new byte[256]);
        await Task.Delay(100);

        // Assert
        Assert.False(cache.TryGetValue("expired-session", out _));
    }

    [Fact]
    public async Task AcquisitionRoutes_ShareRateLimit_WhileHealthRemainsAvailable()
    {
        // Arrange
        var headers = new Mock<IAuthorizationHeaderProvider>();
        headers.Setup(provider => provider.CreateAuthorizationHeaderAsync(
            It.IsAny<IEnumerable<string>>(), It.IsAny<AuthorizationHeaderProviderOptions>(),
            It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>())).ReturnsAsync("test-header");
        using var application = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Sidecar:TokenAcquisitionPermitLimit"] = "1" }));
            builder.ConfigureServices(services =>
            {
                TestAuthenticationHandler.AddAlwaysSucceedTestAuthentication(services);
                services.AddSingleton(headers.Object);
            });
        });
        using var client = application.CreateClient();
        using var first = await client.GetAsync("/AuthorizationHeader/MsGraph");

        // Act
        using var second = await client.GetAsync("/AuthorizationHeaderUnauthenticated/MsGraph");
        using var health = await client.GetAsync("/healthz");

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        headers.Verify(provider => provider.CreateAuthorizationHeaderAsync(
            It.IsAny<IEnumerable<string>>(), It.IsAny<AuthorizationHeaderProviderOptions>(),
            It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("TokenCacheSizeLimitBytes", "0")]
    [InlineData("TokenAcquisitionPermitLimit", "-1")]
    public void InvalidResourceLimits_FailStartup(string setting, string value)
    {
        // Arrange
        // Run the host's startup validator directly; WebApplicationFactory can surface
        // ObjectDisposedException instead when the application fails to start.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [$"Sidecar:{setting}"] = value })
            .Build();
        var services = new ServiceCollection();
        Program.AddSidecarOptions(services, configuration);
        using var serviceProvider = services.BuildServiceProvider();

        // Act
        var exception = Assert.Throws<OptionsValidationException>(
            () => serviceProvider.GetRequiredService<IStartupValidator>().Validate());

        // Assert
        Assert.Equal(typeof(SidecarOptions), exception.OptionsType);
        Assert.Equal($"{setting} must be positive.", Assert.Single(exception.Failures));
    }

    private sealed class TokenCacheWriter(IMemoryCache cache, IOptions<MsalMemoryTokenCacheOptions> options)
        : MsalMemoryTokenCacheProvider(cache, options)
    {
        internal Task WriteAsync(string key, byte[] bytes) => WriteCacheBytesAsync(key, bytes);
    }
}
