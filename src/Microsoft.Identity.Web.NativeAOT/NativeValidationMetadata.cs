// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Identity.Abstractions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect.Configuration;
using Microsoft.IdentityModel.Validators;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeValidationMetadata
{
    // Populated before the environment is published; validation and prefetch only read it.
    private readonly Dictionary<(string Authority, string ClientId), ConfigurationManager<OpenIdConnectConfiguration>> _managers = new();

    internal void Configure(JwtBearerOptions options, MicrosoftIdentityApplicationOptions application)
    {
        // The configured authority supplies signing keys. Issuer validation can also consult
        // the discovery document for the token's protocol version.
        string authority = (application.Authority ?? options.Authority!).TrimEnd('/').ToLowerInvariant();
        string clientId = application.ClientId!;
        options.Authority = authority;
        var primary = GetOrCreate(authority);
        options.ConfigurationManager = primary;
        options.MetadataAddress = primary.MetadataAddress;

        bool isV2 = authority.Contains("/v2.0", StringComparison.Ordinal);
        string v1 = isV2
            ? authority.Replace("/organizations/v2.0", "/common", StringComparison.Ordinal)
                .Replace("/v2.0", string.Empty, StringComparison.Ordinal)
            : authority.Replace("/v1.1", string.Empty, StringComparison.Ordinal);
        GetOrCreate(v1);
        // dSTS exposes v1 and v2 discovery but has no v1.1 document.
        if (!authority.Contains("/dstsv2/", StringComparison.Ordinal))
        {
            GetOrCreate(v1 + "/v1.1");
        }

        if (!isV2)
        {
            GetOrCreate(v1 + "/v2.0");
        }

        var validator = AadIssuerValidator.GetAadIssuerValidator(authority, options.Backchannel,
            issuerAuthority => _managers[(issuerAuthority.TrimEnd('/'), clientId)]);
        options.TokenValidationParameters.IssuerValidator = validator.Validate;

        ConfigurationManager<OpenIdConnectConfiguration> GetOrCreate(string address)
        {
            if (!_managers.TryGetValue((address, clientId), out var manager))
            {
                manager = new ConfigurationManager<OpenIdConnectConfiguration>(
                    address + "/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(),
                    new MetadataDocumentRetriever(options.Backchannel), new OpenIdConnectConfigurationValidator());
                _managers.Add((address, clientId), manager);
            }

            return manager;
        }
    }

    internal static async Task<NativeControlErrorCode> PrefetchAsync(NativeEnvironment environment, IDisposable lease, uint timeoutInSeconds)
    {
        using (lease)
        {
            if (environment.PrefetchConfigurationError != NativeControlErrorCode.Success)
            {
                return environment.PrefetchConfigurationError;
            }

            try
            {
                using var timeout = timeoutInSeconds == 0 ? null : new CancellationTokenSource(TimeSpan.FromSeconds(timeoutInSeconds));
                var token = timeout?.Token ?? new CancellationToken(canceled: true);

                // IdentityModel can cancel a waiter while the shared HTTP fetch continues.
                // The caller that started the fetch receives its actual outcome.
                return await Task.Run(() => environment.Metadata.FetchAsync(token)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return NativeControlErrorCode.UnexpectedPrefetchError;
            }
        }
    }

    private async Task<NativeControlErrorCode> FetchAsync(CancellationToken token)
    {
        try
        {
            foreach (var manager in _managers.Values)
            {
                if (await manager.GetConfigurationAsync(token).ConfigureAwait(false) is null)
                {
                    return NativeControlErrorCode.UnexpectedPrefetchError;
                }
            }

            return _managers.Count == 0 ? NativeControlErrorCode.MissingMetadataManager : NativeControlErrorCode.Success;
        }
        catch (OperationCanceledException)
        {
            return NativeControlErrorCode.PrefetchTimeout;
        }
        catch (Exception)
        {
            return NativeControlErrorCode.MetadataRetrievalFailed;
        }
    }
}
