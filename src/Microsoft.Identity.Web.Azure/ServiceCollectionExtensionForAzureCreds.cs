// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.Identity.Web
{
    /// <summary>
    /// Extension methods for adding Azure credentials to the service collection.
    /// </summary>
    /// <remarks>
    /// Each resolution gets its own mutable options. Use
    /// <see cref="MicrosoftIdentityTokenCredential.WithOptions"/> when sharing a configured
    /// credential with an Azure SDK client.
    /// </remarks>
    public static class ServiceCollectionExtensionForAzureCreds
    {
        /// <summary>
        /// Enables apps to use the <see cref="MicrosoftIdentityTokenCredential"/> for Azure AD authentication. 
        /// </summary>
        /// <param name="services">Service collection where to add the <see cref="MicrosoftIdentityTokenCredential"/>.</param>
        /// <returns>The service collection.</returns>
        public static IServiceCollection AddMicrosoftIdentityAzureTokenCredential(this IServiceCollection services)
        {
            services.AddTransient<MicrosoftIdentityTokenCredential>();
            return services;
        }
    }
}
