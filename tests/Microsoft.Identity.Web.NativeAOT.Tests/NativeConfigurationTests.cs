// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Compliance.Classification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Web.TokenCacheProviders.InMemory;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public sealed partial class NativeConfigurationTests
{
    internal const string Configuration = """
        {
          "Custom": {
            "Instance": "https://login.microsoftonline.com/",
            "TenantId": "tenant",
            "ClientId": "client",
            "SendX5c": false,
            "ClientCapabilities": ["cp1"],
            "ExtraQueryParameters": {
              "slice": "test"
            },
            "ClientCredentials": [
              {
                "SourceType": "ClientSecret",
                "ClientSecret": "synthetic"
              }
            ]
          },
          "DownstreamApis": {
            "Graph": {
              "Scopes": ["https://graph.microsoft.com/.default"],
              "RequestAppToken": true
            }
          },
          "TokenCache": {
            "Memory": {
              "AbsoluteExpirationRelativeToNow": "01:00:00",
              "SizeLimit": 1024,
              "CompactionPercentage": 0.1,
              "ExpirationScanFrequency": "00:00:15",
              "TrackLinkedCacheEntries": true,
              "TrackStatistics": true
            }
          },
          "Logging": {
            "LogLevel": {
              "Default": "Warning",
              "Enabled.Category": "Debug"
            }
          }
        }
        """;

    [Fact]
    public void ConfigurationUsesCaseInsensitiveKeysAndLastDuplicateValues()
    {
        // Arrange
        IConfigurationRoot configuration = NativeConfigurationProvider.Parse("""
            {
              "APP": {
                "ClientId": "old",
                "clientid": "new",
                "ManagedIdentity": {},
                "Null": null
              },
              "Array": [
                ["nested"],
                {
                  "Value": true
                }
              ],
              "Duplicate": {
                "old": 1
              },
              "duplicate": {
                "new": 2
              }
            }
            """);
        try
        {
            // Act and assert
            Assert.Equal("new", configuration["app:CLIENTID"]);
            Assert.True(configuration.GetSection("app:ManagedIdentity").Exists());
            Assert.Equal(string.Empty, configuration["app:Null"]);
            Assert.Equal("nested", configuration["Array:0:0"]);
            Assert.True(configuration.GetValue<bool>("Array:1:Value"));
            Assert.Null(configuration["duplicate:old"]);
            Assert.Equal("2", configuration["Duplicate:new"]);
        }
        finally
        {
            ((IDisposable)configuration).Dispose();
        }
    }

    [Fact]
    public void EnvironmentBindsManagedOptionsAndWiresFilteredSdkLogging()
    {
        // Arrange
        var logging = new NativeLogCallbacks();
        var messages = new List<string>();
        logging.Assign((_, message) => messages.Add(message));
        using (var environment = new NativeEnvironment(Configuration, "custom", logging))
        {
            // Act
            var application = environment.Services.GetRequiredService<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>().CurrentValue;
            var downstream = environment.Services.GetRequiredService<IOptionsMonitor<DownstreamApiOptions>>().Get("Graph");
            ILoggerFactory factory = environment.Services.GetRequiredService<ILoggerFactory>();
            factory.CreateLogger("Disabled.Category").LogInformation("filtered");
            factory.CreateLogger("Enabled.Category").LogDebug(new EventId(42), "Value {Value}", "synthetic");
            factory.CreateLogger("Enabled.Category").LogError(new InvalidOperationException("not-appended"), "managed text");

            // Assert
            Assert.Equal("client", application.ClientId);
            Assert.False(application.SendX5C);
            Assert.Equal("synthetic", Assert.Single(application.ClientCredentials!).ClientSecret);
            Assert.Equal(new[] { "cp1" }, application.ClientCapabilities);
            Assert.Equal("test", application.ExtraQueryParameters!["slice"]);
            Assert.Equal(new[] { "https://graph.microsoft.com/.default" }, downstream.Scopes);
            Assert.True(downstream.RequestAppToken);
            Assert.Equal(TimeSpan.FromHours(1), environment.Services
                .GetRequiredService<IOptions<MsalMemoryTokenCacheOptions>>().Value.AbsoluteExpirationRelativeToNow);
            MemoryCacheOptions cache = environment.Services.GetRequiredService<IOptions<MemoryCacheOptions>>().Value;
            Assert.Equal(1024, cache.SizeLimit);
            Assert.Equal(0.1, cache.CompactionPercentage);
            Assert.Equal(TimeSpan.FromSeconds(15), cache.ExpirationScanFrequency);
            Assert.True(cache.TrackLinkedCacheEntries);
            Assert.True(cache.TrackStatistics);
            Assert.Contains("[Enabled.Category:42] Value synthetic", messages);
            Assert.DoesNotContain(messages, message => message.Contains("filtered", StringComparison.Ordinal)
                || message.Contains("not-appended", StringComparison.Ordinal));
        }

        logging.ConfigurationCompleted(true);
        Assert.Equal("Configuration succeeded.", messages.Last());
        logging.Unassign();
    }

    [Fact]
    public void MissingCacheSettingsPreserveManagedDefaults()
    {
        // Arrange
        using var environment = new NativeEnvironment(
            """
            {
              "AzureAd": {
                "ManagedIdentity": {}
              }
            }
            """, "AzureAd", new NativeLogCallbacks());
        var defaults = new MemoryCacheOptions();

        // Act
        MemoryCacheOptions cache = environment.Services.GetRequiredService<IOptions<MemoryCacheOptions>>().Value;
        MsalMemoryTokenCacheOptions tokenCache = environment.Services.GetRequiredService<IOptions<MsalMemoryTokenCacheOptions>>().Value;

        // Assert
        Assert.Equal(defaults.SizeLimit, cache.SizeLimit);
        Assert.Equal(defaults.CompactionPercentage, cache.CompactionPercentage);
        Assert.Equal(defaults.ExpirationScanFrequency, cache.ExpirationScanFrequency);
        Assert.Equal(defaults.TrackLinkedCacheEntries, cache.TrackLinkedCacheEntries);
        Assert.Equal(defaults.TrackStatistics, cache.TrackStatistics);
        Assert.Equal(new MsalMemoryTokenCacheOptions().AbsoluteExpirationRelativeToNow, tokenCache.AbsoluteExpirationRelativeToNow);
    }

    [Fact]
    public void SdkLoggingRedactsClassifiedValuesBeforeNativeDelivery()
    {
        // Arrange
        const string secret = "synthetic-sensitive-value";
        var logging = new NativeLogCallbacks();
        var messages = new List<string>();
        logging.Assign((_, message) => messages.Add(message));
        using var environment = new NativeEnvironment(Configuration, "Custom", logging);
        ILogger logger = environment.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Native.Redaction");

        // Act
        LogClassifiedValue(logger, secret, "ready");

        // Assert
        string message = Assert.Single(messages);
        Assert.Equal("[Native.Redaction:43] Sensitive [Redacted]; status ready.", message);
        Assert.DoesNotContain(secret, message, StringComparison.Ordinal);
        logging.Unassign();
    }

    [Fact]
    public void FailedReconfigurationPreservesPreviousEnvironment()
    {
        // Arrange
        var runtime = new NativeRuntime(new NativeLogCallbacks());
        runtime.Configure(Configuration, "Custom");
        NativeEnvironment original = runtime.Environment;
        try
        {
            // Act
            Assert.Throws<ArgumentException>(() => runtime.Configure("""
                {
                  "Other": {
                    "ClientId": "bad"
                  }
                }
                """, "Custom"));

            // Assert
            Assert.Same(original, runtime.Environment);
            Assert.Equal("client", runtime.Environment.Services
                .GetRequiredService<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>().CurrentValue.ClientId);
        }
        finally
        {
            original.Dispose();
        }
    }

    [Fact]
    public void NamedApplicationsUseCaseSensitiveManagedOptions()
    {
        // Arrange
        const string json = """
            {
              "AzureAd": {
                "Name": "Other",
                "ClientId": "primary",
                "ManagedIdentity": {}
              },
              "Applications": {
                "other": {
                  "ClientId": "other",
                  "SendX5C": false,
                  "ClientCredentials": [
                    {
                      "SourceType": "ClientSecret",
                      "ClientSecret": "synthetic"
                    }
                  ]
                }
              }
            }
            """;

        // Act
        using var environment = new NativeEnvironment(json, "AzureAd", new NativeLogCallbacks());
        var options = environment.Services.GetRequiredService<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>();

        // Assert
        Assert.Equal("primary", options.CurrentValue.ClientId);
        Assert.Equal("primary", options.Get("Other").ClientId);
        Assert.True(options.CurrentValue.SendX5C);
        Assert.True(options.Get("Other").SendX5C);
        Assert.Equal("other", options.Get("other").ClientId);
        Assert.False(options.Get("other").SendX5C);
        Assert.Null(options.Get("OTHER").ClientId);
    }

    [Fact]
    public void NamedApplicationsRejectExactDuplicateNames()
    {
        // Arrange
        const string json = """
            {
              "AzureAd": {
                "Name": "Duplicate",
                "ManagedIdentity": {}
              },
              "Applications": {
                "Duplicate": {
                  "ManagedIdentity": {}
                }
              }
            }
            """;

        // Act and assert
        Assert.Throws<ArgumentException>(() => new NativeEnvironment(json, "AzureAd", new NativeLogCallbacks()));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("Explicit", "Explicit")]
    public void RootApplicationNamesUseNonemptyOverrides(string name, string expectedName)
    {
        // Arrange
        string json = $$"""
            {
              "AzureAd": {
                "Name": "{{name}}",
                "ClientId": "primary",
                "ManagedIdentity": {},
                "SendX5C": false
              }
            }
            """;

        // Act
        using var environment = new NativeEnvironment(json, "AzureAd", new NativeLogCallbacks());
        var options = environment.Services.GetRequiredService<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>();

        // Assert
        Assert.Equal("primary", options.Get(expectedName).ClientId);
        Assert.False(options.Get(expectedName).SendX5C);
        Assert.False(options.CurrentValue.SendX5C);
    }

    [Theory]
    [InlineData("AzureAd")]
    [InlineData("Custom")]
    public async Task ValidationOnlyConfigurationRegistersManagedBearerServicesAsync(string sectionName)
    {
        // Arrange
        string json = $$"""
            {
              "{{sectionName}}": {
                "Instance": "https://login.microsoftonline.us/",
                "TenantId": "tenant",
                "ClientId": "native-api",
                "Audiences": ["api://native-api"],
                "Protocols": {
                  "Bearer": {
                    "TokenTypes": {
                      "AccessToken": { "AppToken": true, "UserToken": true }
                    }
                  }
                }
              },
              "Applications": {
                "Outbound": {
                  "ClientId": "outbound-client",
                  "ClientCredentials": [
                    { "SourceType": "ClientSecret", "ClientSecret": "synthetic" }
                  ]
                }
              }
            }
            """;

        // Act
        using var environment = new NativeEnvironment(json, sectionName, new NativeLogCallbacks());
        using IServiceScope scope = environment.Services.CreateScope();
        AuthenticationScheme scheme = Assert.Single(await environment.Services
            .GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync());
        JwtBearerOptions jwt = environment.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(scheme.Name);
        var application = environment.Services.GetRequiredService<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>();

        // Assert
        Assert.Equal("https://login.microsoftonline.us/tenant/v2.0", jwt.Authority);
        Assert.NotNull(jwt.ConfigurationManager);
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAuthenticationHandlerProvider>());
        Assert.Equal(new[] { "api://native-api" }, jwt.TokenValidationParameters.ValidAudiences);
        Assert.Null(application.CurrentValue.ClientCredentials);
        Assert.Equal("synthetic", Assert.Single(application.Get("Outbound").ClientCredentials!).ClientSecret);
        Assert.DoesNotContain(scheme.Name, environment.ApplicationNames);
    }

    [Fact]
    public void ValidationSchemeNamesCannotBeUsedAsApplicationSelectors()
    {
        // Arrange
        const string json = """
            {
              "AzureAd": {
                "Name": "IdWeb.Native.Bearer.0",
                "Authority": "https://login.microsoftonline.com/tenant/v2.0",
                "ClientId": "native-api",
                "Audiences": ["native-audience"]
              }
            }
            """;

        // Act and assert
        Assert.Throws<ArgumentException>(() => new NativeEnvironment(json, "AzureAd", new NativeLogCallbacks()));
    }

    [Theory]
    [InlineData("\"Authority\": \"http://login.microsoftonline.com/tenant\"")]
    [InlineData("\"ValidApplicationIds\": [\"orders\", \"*\"]")]
    [InlineData("\"TokenValidationPolicy\": {\"ValidateAudience\": false}")]
    public void MalformedOrUnsupportedInboundTrustPreservesPreviousEnvironment(string setting)
    {
        // Arrange
        var runtime = new NativeRuntime(new NativeLogCallbacks());
        runtime.Configure(Configuration, "Custom");
        using NativeEnvironment previous = runtime.Environment;
        string json = $$"""
            {
              "AzureAd": {
                "Instance": "https://login.microsoftonline.com/",
                "TenantId": "tenant",
                "ClientId": "native-api",
                "Audiences": ["api://native-api"],
                "ClientCredentials": [
                  { "SourceType": "ClientSecret", "ClientSecret": "synthetic" }
                ],
                {{setting}}
              }
            }
            """;

        // Act
        Exception error = Assert.ThrowsAny<Exception>(() => runtime.Configure(json, "AzureAd"));

        // Assert
        Assert.True(error is ArgumentException or NotSupportedException);
        Assert.Same(previous, runtime.Environment);
    }

    [Fact]
    public async Task RetiredValidationServicesRemainUsableUntilLastOperationLeaseIsReleasedAsync()
    {
        // Arrange
        var runtime = new NativeRuntime(new NativeLogCallbacks());
        runtime.Configure(Configuration, "Custom");
        using IDisposable lease = runtime.Acquire(out NativeEnvironment previous);
        AuthenticationScheme scheme = Assert.Single(await previous.Services
            .GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync());
        JwtBearerOptions jwt = previous.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(scheme.Name);

        // Act
        runtime.Configure("""{"AzureAd": {"ManagedIdentity": {}}}""", "AzureAd");
        using NativeEnvironment current = runtime.Environment;

        // Assert
        Assert.NotSame(previous, current);
        Assert.Same(jwt, previous.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(scheme.Name));
        jwt.Backchannel.CancelPendingRequests();
        lease.Dispose();
        Assert.True(SpinWait.SpinUntil(() =>
        {
            try
            {
                _ = previous.Services.GetService<IConfiguration>();
                return false;
            }
            catch (ObjectDisposedException)
            {
                return true;
            }
        }, TimeSpan.FromSeconds(10)));
        Assert.Throws<ObjectDisposedException>(() => jwt.Backchannel.CancelPendingRequests());
    }

    [LoggerMessage(EventId = 43, Level = LogLevel.Warning, Message = "Sensitive {Secret}; status {Status}.")]
    private static partial void LogClassifiedValue(ILogger logger, [SensitiveData] string secret, string status);

    [AttributeUsage(AttributeTargets.Parameter)]
    private sealed class SensitiveDataAttribute : DataClassificationAttribute
    {
        public SensitiveDataAttribute() : base(new DataClassification("NativeAOT.Tests", "Sensitive"))
        {
        }
    }
}
