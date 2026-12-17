// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Abstractions;

namespace Microsoft.Identity.Web
{
    /// <summary>
    /// Extension methods to support downstream API services.
    /// </summary>
    public static class DownstreamApiExtensions
    {
        /// <summary>
        /// Adds a named downstream API service related to a specific configuration section.
        /// </summary>
        /// <param name="services">services.</param>
        /// <param name="serviceName">Name of the configuration for the service.
        /// This is the name used when calling the service from controller/pages.</param>
        /// <param name="configuration">Configuration.</param>
        /// <returns>The builder for chaining.</returns>
        public static IServiceCollection AddDownstreamApi(
            this IServiceCollection services,
            string serviceName,
            IConfiguration configuration)
        {
            _ = Throws.IfNull(services);

            // Help the compiler figure out the type so that the code generator generates
            // the binding code
            services.Configure<DownstreamApiOptions>(serviceName, configuration);
            RegisterDownstreamApi(services);
            return services;
        }

        /// <summary>
        /// Adds a named downstream API service initialized with delegates.
        /// </summary>
        /// <param name="services">services.</param>
        /// <param name="serviceName">Name of the configuration for the service.
        /// This is the name which will be used when calling the service from controller/pages.</param>
        /// <param name="configureOptions">Action to configure the options.</param>
        /// <returns>The builder for chaining.</returns>
        public static IServiceCollection AddDownstreamApi(
            this IServiceCollection services,
            string serviceName,
            Action<DownstreamApiOptions> configureOptions)
        {
            _ = Throws.IfNull(services);

            services.Configure<DownstreamApiOptions>(serviceName, configureOptions);
            RegisterDownstreamApi(services);

            return services;
        }

        /// <summary>
        /// Adds named downstream APIs related to a specific configuration section.
        /// </summary>
        /// <param name="services">
        /// This is the name used when calling the service from controller/pages.</param>
        /// <param name="configurationSection">Configuration section.</param>
        /// <returns>The builder for chaining.</returns>
        public static IServiceCollection AddDownstreamApis(
            this IServiceCollection services,
            IConfigurationSection configurationSection)
        {
            _ = Throws.IfNull(services);

            // Help the compiler figure out the type so that the code generator generates
            // the binding code
            Dictionary<string, DownstreamApiOptions> options =configurationSection.Get<Dictionary<string, DownstreamApiOptions>>()
                ?? new Dictionary<string, DownstreamApiOptions>(StringComparer.OrdinalIgnoreCase);

            foreach (var optionsForService in options.Keys)
            {
                services.Configure<DownstreamApiOptions>(optionsForService, configurationSection.GetSection(optionsForService));
            }
            RegisterDownstreamApi(services);
            return services;
        }

        /// <summary>
        /// Adds named downstream APIs whose options are configured in code.
        /// </summary>
        /// <param name="services">services.</param>
        /// <param name="downstreamApisOptions">Downstream API options, keyed by service name.
        /// The key is the name used when calling the service from controller/pages.</param>
        /// <returns>The builder for chaining.</returns>
        /// <remarks>
        /// Each entry is copied when this method is called, so later changes to the dictionary
        /// or to the options instances it contains do not affect the registered options.
        /// </remarks>
        public static IServiceCollection AddDownstreamApis(
            this IServiceCollection services,
            IDictionary<string, DownstreamApiOptions> downstreamApisOptions)
        {
            _ = Throws.IfNull(services);
            _ = Throws.IfNull(downstreamApisOptions);

            foreach (KeyValuePair<string, DownstreamApiOptions> entry in downstreamApisOptions)
            {
                if (entry.Value is null)
                {
                    throw new ArgumentException(
                        $"The options for downstream API '{entry.Key}' must not be null.",
                        nameof(downstreamApisOptions));
                }

                DownstreamApiOptions snapshot = new DownstreamApiOptions(entry.Value);
                CopyMutableState(entry.Value, snapshot);
                services.Configure<DownstreamApiOptions>(entry.Key, options => CopyOptions(snapshot, options));
            }

            RegisterDownstreamApi(services);
            return services;
        }

        private static void CopyOptions(DownstreamApiOptions source, DownstreamApiOptions target)
        {
            target.BaseUrl = source.BaseUrl;
            target.RelativePath = source.RelativePath;
            target.HttpMethod = source.HttpMethod;
            target.CustomizeHttpRequestMessage = source.CustomizeHttpRequestMessage;
            target.OnBeforeAuthHeaderCreation = source.OnBeforeAuthHeaderCreation;
            target.OnAfterAuthHeaderCreation = source.OnAfterAuthHeaderCreation;
            target.ProtocolScheme = source.ProtocolScheme;
            target.RequestAppToken = source.RequestAppToken;
            target.Serializer = source.Serializer;
            target.Deserializer = source.Deserializer;
            target.AcceptHeader = source.AcceptHeader;
            target.ContentType = source.ContentType;
            CopyMutableState(source, target);
        }

        private static void CopyMutableState(DownstreamApiOptions source, DownstreamApiOptions target)
        {
            target.AcquireTokenOptions = source.AcquireTokenOptions.Clone();
            OptionsDictionaryCloner.Copy(source.AcquireTokenOptions, target.AcquireTokenOptions);
            target.ExtraHeaderParameters = OptionsDictionaryCloner.Clone(source.ExtraHeaderParameters);
            target.ExtraQueryParameters = OptionsDictionaryCloner.Clone(source.ExtraQueryParameters);
            target.Scopes = source.Scopes?.ToArray();
        }

        internal /* for unit tests*/ static void RegisterDownstreamApi(IServiceCollection services)
        {
            ServiceDescriptor? tokenAcquisitionService = services.FirstOrDefault(s => s.ServiceType == typeof(ITokenAcquisition));
            ServiceDescriptor? downstreamApi = services.FirstOrDefault(s => s.ServiceType == typeof(IDownstreamApi));

            if (tokenAcquisitionService != null)
            {
                if (downstreamApi != null)
                {
                    if (downstreamApi.Lifetime != tokenAcquisitionService.Lifetime)
                    {
                        services.Remove(downstreamApi);
                        AddDownstreamApiWithLifetime(services, tokenAcquisitionService.Lifetime);
                    }
                }
                else
                {
                    AddDownstreamApiWithLifetime(services, tokenAcquisitionService.Lifetime);
                }
            }
            else
            {
                services.AddScoped<IDownstreamApi, DownstreamApi>();
            }
        }

        internal static /* for unit tests*/ void AddDownstreamApiWithLifetime(IServiceCollection services, ServiceLifetime lifetime)
        {
            if (lifetime == ServiceLifetime.Singleton)
            {
                services.AddSingleton<IDownstreamApi, DownstreamApi>();
            }
            else
            {
                services.AddScoped<IDownstreamApi, DownstreamApi>();
            }
        }

#if NETCOREAPP
        /// <summary>
        /// Adds a named downstream web service related to a specific configuration section.
        /// </summary>
        /// <param name="builder">Builder.</param>
        /// <param name="serviceName">Name of the configuration for the service.
        /// This is the name used when calling the service from controller/pages.</param>
        /// <param name="configuration">Configuration.</param>
        /// <returns>The builder for chaining.</returns>
        public static MicrosoftIdentityAppCallsWebApiAuthenticationBuilder AddDownstreamApi(
            this MicrosoftIdentityAppCallsWebApiAuthenticationBuilder builder,
            string serviceName,
            IConfiguration configuration)
        {
            _ = Throws.IfNull(builder);

            builder.Services.AddDownstreamApi(serviceName, configuration);
            return builder;
        }

        /// <summary>
        /// Adds a named downstream API service initialized with delegates.
        /// </summary>
        /// <param name="builder">Builder.</param>
        /// <param name="serviceName">Name of the configuration for the service.
        /// This is the name which will be used when calling the service from controller/pages.</param>
        /// <param name="configureOptions">Action to configure the options.</param>
        /// <returns>The builder for chaining.</returns>
        public static MicrosoftIdentityAppCallsWebApiAuthenticationBuilder AddDownstreamApi(
            this MicrosoftIdentityAppCallsWebApiAuthenticationBuilder builder,
            string serviceName,
            Action<DownstreamApiOptions> configureOptions)
        {
            _ = Throws.IfNull(builder);

            builder.Services.AddDownstreamApi(serviceName, configureOptions);
            return builder;
        }
#endif
    }
}
