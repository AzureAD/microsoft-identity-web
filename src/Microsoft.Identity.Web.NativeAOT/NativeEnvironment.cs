// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Web.NativeAOT.Policy;
using Microsoft.Identity.Web.Policy;
using Microsoft.Identity.Web.TokenCacheProviders.InMemory;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeEnvironment : IDisposable
{
    // Publication owns one reference. Zero is terminal, so a stale reader cannot revive a retired environment.
    private int _references = 1;
    private int _disposed;
    private readonly NativeLogCallbacks _logging;

    internal NativeEnvironment(string json, string sectionName, NativeLogCallbacks logging)
        : this(json, sectionName, logging, null)
    {
    }

    internal NativeEnvironment(string json, string sectionName, NativeLogCallbacks logging, Func<HttpMessageHandler>? metadataHandler)
    {
        _logging = logging;
        Configuration = NativeConfigurationProvider.Parse(json);
        ServiceProvider? provider = null;

        try
        {
            IConfigurationSection selectedSection = Configuration.GetSection(sectionName);
            if (string.IsNullOrWhiteSpace(sectionName) || !selectedSection.Exists())
            {
                throw new ArgumentException("The selected application configuration section is missing.");
            }

            var applications = new Dictionary<string, IConfigurationSection>(StringComparer.Ordinal);

            foreach (IConfigurationSection section in Configuration.GetChildren()
                .Where(section => section.Path.Equals(sectionName, StringComparison.OrdinalIgnoreCase)
                    || section.Key.Equals("AzureAd", StringComparison.OrdinalIgnoreCase)
                    || (section.GetSection("ClientCredentials").Exists()
                        && (section["Instance"] is not null || section["Authority"] is not null))))
            {
                string? name = section["Name"];
                if (string.IsNullOrEmpty(name))
                {
                    name = section.Path.Equals(sectionName, StringComparison.OrdinalIgnoreCase)
                        ? Options.DefaultName
                        : section.Key;
                }

                AddApplication(applications, name, section);
            }

            foreach (IConfigurationSection section in Configuration.GetSection("Applications").GetChildren())
            {
                AddApplication(applications, section.Key, section);
            }

            ApplicationNames = new HashSet<string>(applications.Keys, StringComparer.Ordinal);
            DownstreamApiNames = new HashSet<string>(Configuration.GetSection("DownstreamApis").GetChildren()
                .Select(section => section.Key), StringComparer.Ordinal);

            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(Configuration);

            services.ConfigureAll<MicrosoftIdentityApplicationOptions>(options => options.SendX5C = true);
            services.Configure<MicrosoftIdentityApplicationOptions>(selectedSection);

            foreach (var application in applications)
            {
                if (application.Key != Options.DefaultName)
                {
                    services.Configure<MicrosoftIdentityApplicationOptions>(application.Key, application.Value);
                }
            }

            services.AddRedaction(builder => builder.SetFallbackRedactor<NativeLogRedactor>());
            services.AddLogging(builder => builder.EnableRedaction()
                .AddConfiguration(Configuration.GetSection("Logging"))
                .AddProvider(new NativeSdkLoggerProvider(logging)));

            services.AddSingleton<IMsalHttpClientFactory, NativeMsalHttpClientFactory>();
            services.AddTokenAcquisition(isTokenAcquisitionSingleton: false);
            services.AddSingleton<ICustomSignedAssertionProvider, NativeClientAssertionProvider>();
            services.AddHttpClient();

            ValidationPolicies = InboundValidationPolicy.Register(
                services, selectedSection, "IdWeb.Native.Bearer.", enablePolicyExtensions: true);
            var metadataClient = services.AddHttpClient("NativeValidationPolicy")
                .SetHandlerLifetime(TimeSpan.FromMinutes(5))
                .UseSocketsHttpHandler((handler, _) =>
                {
                    handler.AllowAutoRedirect = false;
                    handler.UseCookies = false;
                    handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
                });
            if (metadataHandler is not null)
            {
                metadataClient.ConfigurePrimaryHttpMessageHandler(metadataHandler);
            }

            var metadata = selectedSection.Get<NativeMetadataOptions>() ?? new NativeMetadataOptions();
            foreach (var section in selectedSection.GetSection("InboundPolicies").GetChildren())
            {
                // Binding validates policy values. The selected application controls startup and HTTP timeouts.
                _ = section.Get<NativeMetadataOptions>();
            }

            if (metadata.RequestOidcMetadataTimeout is int requestTimeout && requestTimeout != 0)
            {
                if (requestTimeout is > 0 and <= int.MaxValue / 1000)
                {
                    metadataClient.ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(requestTimeout));
                }
                else
                {
                    logging.Dispatch(Microsoft.Extensions.Logging.LogLevel.Warning, "RequestOidcMetadataTimeout is out of range. Using the default HTTP timeout.");
                }
            }

            if (metadata.PrefetchOidcMetadata)
            {
                PrefetchTimeout = (uint)Math.Max(1, metadata.PrefetchOidcMetadataTimeout);
            }

            if (metadata.UseDistributedOidcMetadataCache == true)
            {
                ValidationConfigurationError = "Distributed OIDC metadata caching requires a registered distributed cache.";
            }

            foreach (InboundValidationPolicy policy in ValidationPolicies)
            {
                if (ApplicationNames.Contains(policy.Scheme))
                {
                    throw new ArgumentException("An application name conflicts with an internal validation scheme.");
                }

                services.AddOptions<JwtBearerOptions>(policy.Scheme)
                    .Configure<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>((bearer, applications) =>
                    {
                        InboundTokenRestrictions.Configure(bearer, policy);
                        Metadata.Configure(bearer, applications.Get(policy.Scheme));
                    });
            }

            services.AddInMemoryTokenCaches();
            IConfigurationSection memoryCache = Configuration.GetSection("TokenCache:Memory");
            services.Configure<MsalMemoryTokenCacheOptions>(options =>
                options.AbsoluteExpirationRelativeToNow = memoryCache.GetValue(
                    nameof(MsalMemoryTokenCacheOptions.AbsoluteExpirationRelativeToNow), options.AbsoluteExpirationRelativeToNow));
            services.Configure<MemoryCacheOptions>(options =>
            {
                options.SizeLimit = memoryCache.GetValue(nameof(MemoryCacheOptions.SizeLimit), options.SizeLimit);
                options.CompactionPercentage = memoryCache.GetValue(nameof(MemoryCacheOptions.CompactionPercentage), options.CompactionPercentage);
                options.ExpirationScanFrequency = memoryCache.GetValue(nameof(MemoryCacheOptions.ExpirationScanFrequency), options.ExpirationScanFrequency);
                options.TrackLinkedCacheEntries = memoryCache.GetValue(nameof(MemoryCacheOptions.TrackLinkedCacheEntries), options.TrackLinkedCacheEntries);
                options.TrackStatistics = memoryCache.GetValue(nameof(MemoryCacheOptions.TrackStatistics), options.TrackStatistics);
            });

            services.AddDownstreamApis(Configuration.GetSection("DownstreamApis"));

            if (Configuration.GetSection("CloudMetadata").Exists())
            {
                services.AddCloudMetadata(Configuration.GetSection("CloudMetadata"));
            }

            if (Configuration.GetValue<bool>("KeyAttestation:Enabled"))
            {
                services.AddMicrosoftIdentityWebKeyAttestation();
            }

            provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

            var options = provider.GetRequiredService<IOptionsMonitor<MicrosoftIdentityApplicationOptions>>();
            ValidateApplication(options.CurrentValue, selectedSection, ValidationPolicies.Count != 0);

            foreach (var application in applications)
            {
                ValidateApplication(options.Get(application.Key), application.Value,
                    ValidationPolicies.Count != 0
                    && application.Value.Path.Equals(selectedSection.Path, StringComparison.OrdinalIgnoreCase));
            }

            if (ValidationPolicies.Count != 0)
            {
                var validation = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();

                foreach (InboundValidationPolicy policy in ValidationPolicies)
                {
                    var bearer = validation.Get(policy.Scheme);
                    ValidationConfigurationError ??= InboundTokenRestrictions.GetConfigurationError(policy, bearer);
                }

                if (ValidationConfigurationError is not null)
                {
                    PrefetchConfigurationError = NativeControlErrorCode.UnexpectedPrefetchError;
                }
            }
            else if (!string.IsNullOrWhiteSpace(options.CurrentValue.ClientId))
            {
                // An implicit client policy without an authority has no discovery URI to retrieve.
                PrefetchConfigurationError = NativeControlErrorCode.MetadataRetrievalFailed;
            }
            else if (PrefetchTimeout.HasValue)
            {
                throw new ArgumentException("Startup metadata prefetch requires a client ID.");
            }
            else
            {
                PrefetchConfigurationError = NativeControlErrorCode.NoInboundPolicies;
            }

            var downstream = provider.GetRequiredService<IOptionsMonitor<DownstreamApiOptions>>();

            foreach (IConfigurationSection service in Configuration.GetSection("DownstreamApis").GetChildren())
            {
                _ = downstream.Get(service.Key);
            }

            _ = provider.GetRequiredService<IOptions<MsalMemoryTokenCacheOptions>>().Value;
            _ = provider.GetRequiredService<IOptions<MemoryCacheOptions>>().Value;

            Services = provider;
        }
        catch
        {
            provider?.Dispose();
            ((IDisposable)Configuration).Dispose();
            throw;
        }
    }

    internal IConfigurationRoot Configuration { get; }
    internal ServiceProvider Services { get; }
    internal HashSet<string> ApplicationNames { get; }
    internal HashSet<string> DownstreamApiNames { get; }
    internal IReadOnlyList<InboundValidationPolicy> ValidationPolicies { get; }
    internal string? ValidationConfigurationError { get; }
    internal NativeValidationMetadata Metadata { get; } = new();
    internal uint? PrefetchTimeout { get; }
    internal NativeControlErrorCode PrefetchConfigurationError { get; }

    internal bool TryRetain()
    {
        int references = Volatile.Read(ref _references);
        while (references != 0)
        {
            int observed = Interlocked.CompareExchange(ref _references, checked(references + 1), references);
            if (observed == references)
            {
                return true;
            }

            references = observed;
        }

        return false;
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref _references) != 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                Dispose();
            }
            catch (Exception)
            {
                _logging.EnvironmentDisposalFailed();
            }
        });
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            try
            {
                Services.Dispose();
            }
            finally
            {
                ((IDisposable)Configuration).Dispose();
            }
        }
    }

    private static void AddApplication(Dictionary<string, IConfigurationSection> applications, string name, IConfigurationSection section)
    {
        if ((name.Length != 0 && string.IsNullOrWhiteSpace(name)) || !applications.TryAdd(name, section))
        {
            throw new ArgumentException("Application names must be unique and cannot contain only whitespace.");
        }
    }

    private static void ValidateApplication(
        MicrosoftIdentityApplicationOptions options, IConfigurationSection section, bool hasValidationPolicy)
    {
        if (!hasValidationPolicy && !section.GetSection("ManagedIdentity").Exists()
            && (string.IsNullOrWhiteSpace(options.ClientId) || options.ClientCredentials?.Any() != true))
        {
            throw new ArgumentException("A client ID and credentials, or managed identity, are required.");
        }
    }
}
