// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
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
