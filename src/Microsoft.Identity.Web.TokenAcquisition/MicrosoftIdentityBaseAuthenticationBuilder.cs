// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Abstractions;
using Microsoft.IdentityModel.LoggingExtensions;
using Microsoft.IdentityModel.Logging;
using System.Diagnostics.CodeAnalysis;

namespace Microsoft.Identity.Web
{
    /// <summary>
    /// Base class for web app and web API Microsoft Identity authentication
    /// builders.
    /// </summary>
    public class MicrosoftIdentityBaseAuthenticationBuilder
    {
        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="services">The services being configured.</param>
        /// <param name="configurationSection">Optional configuration section.</param>
        [RequiresUnreferencedCode("Calls Microsoft.Extensions.Configuration.ConfigurationBinder.Bind(IConfiguration, Object).")]
        [RequiresDynamicCode("Calls Microsoft.Extensions.Configuration.ConfigurationBinder.Bind(IConfiguration, Object).")]
        protected MicrosoftIdentityBaseAuthenticationBuilder(
            IServiceCollection services,
            IConfigurationSection? configurationSection = null)
        {
            Services = services;
            ConfigurationSection = configurationSection;

            LoggingOptions logOptions = new LoggingOptions();
            configurationSection?.Bind(logOptions);
            IdentityModelEventSource.ShowPII = logOptions.EnablePiiLogging;

            // Only turn this on, never off, so a value set in code before the builder runs is kept.
            if (logOptions.EnablePiiLogging && logOptions.LogCompleteSecurityArtifact)
            {
                IdentityModelEventSource.LogCompleteSecurityArtifact = true;
            }
        }

        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        [RequiresUnreferencedCode("Calls Microsoft.Extensions.Configuration.ConfigurationBinder.GetValue")]
        [RequiresDynamicCode("Calls Microsoft.Extensions.Configuration.ConfigurationBinder.GetValue")]
        internal static void SetIdentityModelLogger(IServiceProvider serviceProvider)
        {
            if (serviceProvider != null)
            {
                var config = serviceProvider.GetRequiredService<IConfiguration>();
                var loglevel = config.GetValue<string>("Logging:LogLevel:Microsoft.Identity.Web");

                // initialize logger only once
                // If the user has configured LogLevel.None, don't initialize the logger
                if (LogHelper.Logger != NullIdentityModelLogger.Instance ||
                    loglevel == LogLevel.None.ToString())
                    return;

                // check if an ILogger was already created by user
                ILogger? logger = serviceProvider.GetService<ILogger<IdentityLoggerAdapter>>();
                if (logger == null)
                {
                    var loggerFactory = serviceProvider.GetService<ILoggerFactory>();
                    if (loggerFactory != null)
                        logger = loggerFactory.CreateLogger<IdentityLoggerAdapter>();
                }

                // return if user hasn't configured any logging
                if (logger == null)
                    return;

                // initialize Wilson logger
                IIdentityLogger identityLogger = new IdentityLoggerAdapter(logger);
                LogHelper.Logger = identityLogger;
            }
        }

        /// <summary>
        /// The services being configured.
        /// </summary>
        public IServiceCollection Services { get; private set; }

        /// <summary>
        /// Configuration section from which to bind options.
        /// </summary>
        /// <remarks>It can be null if the configuration happens with delegates
        /// rather than configuration.</remarks>
        protected IConfigurationSection? ConfigurationSection { get; set; }
    }
}
