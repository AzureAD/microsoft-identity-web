// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Identity.Client;
using Microsoft.IdentityModel.LoggingExtensions;

namespace Microsoft.Identity.Web;

internal partial class TokenAcquisition
{
    private async Task<AuthenticationResult> GetAuthenticationResultByIntegratedWindowsAuthenticationAsync(
        IEnumerable<string> scopes,
        string? tenantId,
        string? userFlow,
        MergedOptions mergedOptions,
        TokenAcquisitionOptions options,
        string username)
    {
        options.CancellationToken.ThrowIfCancellationRequested();

        if (mergedOptions.IsB2C || mergedOptions.PreserveAuthority || !string.IsNullOrEmpty(userFlow)
            || !string.IsNullOrEmpty(options.UserFlow))
        {
            throw new NotSupportedException("Integrated Windows Authentication requires a Microsoft Entra workforce authority without a user flow.");
        }

        if (mergedOptions.AgentContext is not null || options.ManagedIdentity is not null
            || options.FmiPath is not null || options.LongRunningWebApiSessionKey is not null
            || options.PoPConfiguration is not null || options.PopPublicKey is not null || options.PopClaim is not null
            || (options.ExtraParameters is not null
                && (options.ExtraParameters.ContainsKey(Constants.ClientAssertion)
                    || options.ExtraParameters.ContainsKey(Constants.ExtraBodyParametersKey))))
        {
            throw new NotSupportedException("Integrated Windows Authentication cannot be combined with agent, managed identity, client assertion, extra body, long-running on-behalf-of, or proof-of-possession options.");
        }

        string? effectiveTenant = tenantId ?? options.Tenant ?? mergedOptions.TenantId;
        if (string.IsNullOrEmpty(effectiveTenant)
            || string.Equals(effectiveTenant, "common", StringComparison.OrdinalIgnoreCase)
            || string.Equals(effectiveTenant, "consumers", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Integrated Windows Authentication requires a tenant-specific or organizations authority.", nameof(tenantId));
        }

        mergedOptions.PrepareAuthorityInstanceForMsal();
        string authority = $"{mergedOptions.PreparedInstance}organizations/";

        // Public-client serialization is not partitioned by MSAL. Use a fresh cache per
        // acquisition so persisting one account cannot include another Windows user's tokens.
        IPublicClientApplication application = BuildPublicClientApplication(mergedOptions, authority);

        // A username is only a discovery hint, not proof of the caller's Windows identity.
        // Always perform IWA; a shared cache must not authenticate a user by username alone.
#pragma warning disable CS0618 // IWA is intentional for existing deployments; WAM would change the authentication flow.
        AcquireTokenByIntegratedWindowsAuthParameterBuilder builder = application.AcquireTokenByIntegratedWindowsAuth(scopes);
#pragma warning restore CS0618

        builder.WithClaims(options.Claims);
        builder.WithTenantId(effectiveTenant);

        if (options.CorrelationId.HasValue)
        {
            builder.WithCorrelationId(options.CorrelationId.Value);
        }

        if (!string.IsNullOrEmpty(username))
        {
            builder.WithUsername(username);
        }

        var extraQueryParameters = MergeExtraQueryParameters(mergedOptions, options);
        if (extraQueryParameters is not null)
        {
            builder.WithExtraQueryParameters(extraQueryParameters);
        }

        return await builder.ExecuteAsync(options.CancellationToken).ConfigureAwait(false);
    }

    private IPublicClientApplication BuildPublicClientApplication(MergedOptions mergedOptions, string authority)
    {
        PublicClientApplicationBuilder builder = PublicClientApplicationBuilder
            .Create(mergedOptions.ClientId)
            .WithAuthority(authority)
            .WithHttpClientFactory(_httpClientFactory)
            .WithLogging(
                new IdentityLoggerAdapter(_logger),
                enablePiiLogging: mergedOptions.ConfidentialClientApplicationOptions.EnablePiiLogging)
            .WithClientCapabilities(mergedOptions.ConfidentialClientApplicationOptions.ClientCapabilities);

        IPublicClientApplication application = builder.Build();
        _tokenCacheProvider.Initialize(application.UserTokenCache);

        return application;
    }
}
