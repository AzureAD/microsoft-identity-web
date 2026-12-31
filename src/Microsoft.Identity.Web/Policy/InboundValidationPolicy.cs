// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Abstractions;
using Microsoft.IdentityModel.Validators;

namespace Microsoft.Identity.Web.Policy;

internal sealed class InboundValidationPolicy
{
    private readonly string _clientId;
    private readonly string? _instance;
    private readonly string? _tenantId;
    private readonly string? _authority;
    private readonly bool _allowAudienceTrailingSlashes;
    private readonly bool _allowAudienceCaseInsensitivity;
    private readonly bool _allowKeysFromMultipleCloudInstances;

    private InboundValidationPolicy(
        IConfigurationSection root, IConfigurationSection? policy, string authenticationSchemePrefix, int index,
        bool enablePolicyExtensions)
    {
        Scheme = authenticationSchemePrefix + index.ToString(CultureInfo.InvariantCulture);
        Label = policy?["Label"] ?? Guid.NewGuid().ToString();
        if (policy is not null)
        {
            if (string.IsNullOrWhiteSpace(policy["Label"]) || policy.Value is not null)
            {
                throw new ArgumentException("Each inbound policy must be an object with a nonempty Label.");
            }

            ValidatePolicyKeys(policy, enablePolicyExtensions);
        }

        _clientId = ReadValue(root, policy, "ClientId")
            ?? throw new ArgumentException("ClientId is required for inbound validation.");
        _instance = ReadValue(root, policy, "Instance");
        _tenantId = ReadValue(root, policy, "TenantId");
        _authority = ReadValue(root, policy, "Authority");
        if (string.IsNullOrWhiteSpace(_clientId))
        {
            throw new ArgumentException("ClientId cannot be empty.");
        }

        if (_authority is not null)
        {
            ValidateHttpsAddress(_authority);
        }
        else
        {
            ValidateHttpsAddress(_instance);
            if (string.IsNullOrWhiteSpace(_tenantId) || _tenantId.IndexOfAny(['/', '\\', '?', '#']) >= 0)
            {
                throw new ArgumentException("TenantId is required and must be a tenant identifier.");
            }
        }

        var audiences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        audiences.UnionWith(ReadList(policy, "Audiences"));
        audiences.UnionWith(ReadList(root, "Audiences"));
        AddAudience(audiences, policy?["Audience"]);
        AddAudience(audiences, root["Audience"]);
        if (!enablePolicyExtensions && audiences.Any(audience => audience.Contains('*', StringComparison.Ordinal)))
        {
            throw new NotSupportedException("Wildcard audiences are not supported.");
        }

        Audiences = audiences.ToArray();
        ValidTenantIds = ReadInheritedList(root, policy, "ValidTenantIds");
        ValidApplicationIds = ReadInheritedList(root, policy, "ValidApplicationIds");
        if (ValidApplicationIds.Count > 1 && ValidApplicationIds.Contains("*", StringComparer.Ordinal))
        {
            throw new ArgumentException("The wildcard application ID must be the only entry.");
        }

        _allowAudienceTrailingSlashes = ReadFlag(root, policy, "AllowAudienceTrailingSlashes");
        _allowAudienceCaseInsensitivity = ReadFlag(root, policy, "AllowAudienceCaseInsensitivity");
        _allowKeysFromMultipleCloudInstances = ReadFlag(root, policy, "AllowKeysFromMultipleCloudInstances");

        ValidateSupportedSettings(root, enablePolicyExtensions);
        if (policy is not null)
        {
            ValidateSupportedSettings(policy, enablePolicyExtensions);
        }

        AllowTokensWithoutOid = enablePolicyExtensions && ReadFlag(root, policy, "AllowTokensWithoutOid");
        var protocols = new Dictionary<string, IConfigurationSection>(StringComparer.OrdinalIgnoreCase);
        foreach (IConfigurationSection protocol in root.GetSection("Protocols").GetChildren())
        {
            protocols[protocol.Key] = protocol;
        }

        if (policy is not null)
        {
            foreach (IConfigurationSection protocol in policy.GetSection("Protocols").GetChildren())
            {
                protocols[protocol.Key] = protocol;
            }
        }

        MissingPolicyProtocol = policy is not null && protocols.Count == 0;
        AllowAppTokens = AllowUserTokens = protocols.Count == 0;
        foreach (var protocol in protocols)
        {
            if (!protocol.Key.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException("Only the Bearer protocol is supported.");
            }

            foreach (IConfigurationSection setting in protocol.Value.GetChildren())
            {
                if (!setting.Key.Equals("TokenTypes", StringComparison.OrdinalIgnoreCase))
                {
                    throw new NotSupportedException("Unsupported Bearer protocol setting.");
                }
            }

            IConfigurationSection tokenTypes = protocol.Value.GetSection("TokenTypes");
            foreach (IConfigurationSection type in tokenTypes.GetChildren())
            {
                if (!type.Key.Equals("AccessToken", StringComparison.OrdinalIgnoreCase))
                {
                    throw new NotSupportedException("Only Bearer AccessToken policies are supported.");
                }
            }

            IConfigurationSection accessToken = tokenTypes.GetSection("AccessToken");
            foreach (IConfigurationSection setting in accessToken.GetChildren())
            {
                if (!setting.Key.Equals("AppToken", StringComparison.OrdinalIgnoreCase)
                    && !setting.Key.Equals("UserToken", StringComparison.OrdinalIgnoreCase)
                    && !(enablePolicyExtensions && setting.Key.Equals("AllowMissingIdTypeClaim", StringComparison.OrdinalIgnoreCase)))
                {
                    throw new NotSupportedException("Unsupported access-token policy setting.");
                }
            }

            AllowAppTokens = ReadBoolean(accessToken, "AppToken") ?? false;
            AllowUserTokens = ReadBoolean(accessToken, "UserToken") ?? false;
            AllowMissingIdTypeClaim = enablePolicyExtensions && ReadBoolean(accessToken, "AllowMissingIdTypeClaim") == true;
            if (!enablePolicyExtensions && !AllowAppTokens && !AllowUserTokens)
            {
                throw new ArgumentException("At least one Bearer access-token type must be enabled.");
            }
        }
    }

    internal string Scheme { get; }
    internal string Label { get; }
    internal IReadOnlyList<string> Audiences { get; }
    internal IReadOnlyList<string> ValidTenantIds { get; }
    internal IReadOnlyList<string> ValidApplicationIds { get; }
    internal bool AllowTokensWithoutOid { get; }
    internal bool MissingPolicyProtocol { get; }
    internal bool AllowMissingIdTypeClaim { get; }
    internal bool AllowAppTokens { get; }
    internal bool AllowUserTokens { get; }

    internal static IReadOnlyList<InboundValidationPolicy> Create(
        IConfigurationSection section, string authenticationSchemePrefix)
    {
        return Create(section, authenticationSchemePrefix, enablePolicyExtensions: false);
    }

    private static IReadOnlyList<InboundValidationPolicy> Create(
        IConfigurationSection section, string authenticationSchemePrefix, bool enablePolicyExtensions)
    {
        IConfigurationSection inboundPolicies = section.GetSection("InboundPolicies");
        if (inboundPolicies.Value is not null)
        {
            throw new ArgumentException("InboundPolicies must be an array.");
        }

        IConfigurationSection[] sections = inboundPolicies.GetChildren().ToArray();
        bool hasInboundSettings = sections.Length != 0
            || section.GetSection("Protocols").Exists()
            || section.GetSection("Audiences").Exists()
            || section["Audience"] is not null;
        bool hasAuthority = section["Authority"] is not null
            || (section["Instance"] is not null && section["TenantId"] is not null);
        if (!hasInboundSettings && (!hasAuthority || section["ClientId"] is null))
        {
            return [];
        }

        var policies = new List<InboundValidationPolicy>();
        if (sections.Length == 0)
        {
            policies.Add(new InboundValidationPolicy(section, null, authenticationSchemePrefix, 0, enablePolicyExtensions));
        }
        else
        {
            foreach (IConfigurationSection policy in sections)
            {
                if (!int.TryParse(policy.Key, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                {
                    throw new ArgumentException("InboundPolicies must be an array.");
                }

                policies.Add(new InboundValidationPolicy(section, policy, authenticationSchemePrefix, policies.Count, enablePolicyExtensions));
            }
        }

        return policies.AsReadOnly();
    }

#if NET10_0_OR_GREATER
    internal static IReadOnlyList<InboundValidationPolicy> Register(
        IServiceCollection services, IConfigurationSection section, string authenticationSchemePrefix)
    {
        return Register(services, section, authenticationSchemePrefix, enablePolicyExtensions: false);
    }

    internal static IReadOnlyList<InboundValidationPolicy> Register(
        IServiceCollection services, IConfigurationSection section, string authenticationSchemePrefix, bool enablePolicyExtensions)
    {
        IReadOnlyList<InboundValidationPolicy> policies = Create(section, authenticationSchemePrefix, enablePolicyExtensions);
        if (policies.Count == 0)
        {
            return policies;
        }

        services.AddKeyedSingleton<HttpClient>(typeof(InboundValidationPolicy),
            static (provider, _) => provider.GetRequiredService<IHttpClientFactory>().CreateClient("NativeValidationPolicy"));
        foreach (InboundValidationPolicy policy in policies)
        {
            services.AddAuthentication().AddMicrosoftIdentityWebApiAot(
                policy.ConfigureApplication, policy.Scheme, policy.ConfigureJwtBearer);
            services.AddOptions<JwtBearerOptions>(policy.Scheme)
                .Configure<IServiceProvider>((options, provider) =>
                    options.Backchannel = provider.GetRequiredKeyedService<HttpClient>(typeof(InboundValidationPolicy)));
        }

        return policies;
    }
#endif

    private void ConfigureApplication(MicrosoftIdentityApplicationOptions options)
    {
        options.ClientId = _clientId;
        options.Instance = _instance;
        options.TenantId = _tenantId;
        options.Authority = _authority;
        // Authentication does not replace the host's authorization decisions.
        options.AllowWebApiToBeAuthorizedByACL = true;
    }

    private void ConfigureJwtBearer(JwtBearerOptions options)
    {
        options.MapInboundClaims = false;
        options.RequireHttpsMetadata = true;
        options.TokenValidationParameters.ValidAudiences = Audiences;
        options.TokenValidationParameters.ValidateIssuerSigningKey = true;
        options.TokenValidationParameters.RoleClaimType = "roles";
        options.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience = _allowAudienceTrailingSlashes;
        options.TokenValidationParameters.IgnoreCaseWhenValidatingAudience = _allowAudienceCaseInsensitivity;
        if (!_allowKeysFromMultipleCloudInstances)
        {
            options.TokenValidationParameters.EnableEntraIdSigningKeyCloudInstanceValidation();
        }
    }

    private static string? ReadValue(IConfigurationSection root, IConfigurationSection? policy, string key) =>
        policy?[key] ?? root[key];

    private static bool ReadFlag(IConfigurationSection root, IConfigurationSection? policy, string key) =>
        (policy is null ? null : ReadBoolean(policy, key)) ?? ReadBoolean(root, key) ?? false;

    private static bool? ReadBoolean(IConfigurationSection section, string key)
    {
        string? value = section[key];
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (bool.TryParse(value, out bool flag))
        {
            return flag;
        }

        throw new InvalidOperationException($"The configuration value at '{section.Path}:{key}' must be a Boolean.");
    }

    private static IReadOnlyList<string> ReadInheritedList(
        IConfigurationSection root, IConfigurationSection? policy, string key)
    {
        string[] values = ReadList(policy, key);
        return values.Length == 0 ? ReadList(root, key) : values;
    }

    private static string[] ReadList(IConfigurationSection? section, string key)
    {
        if (section is null)
        {
            return [];
        }

        IConfigurationSection list = section.GetSection(key);
        if (list.Value is not null)
        {
            throw new ArgumentException("Inbound policy lists must be arrays.");
        }

        return list.GetChildren().Select(entry =>
        {
            if (!int.TryParse(entry.Key, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                || string.IsNullOrWhiteSpace(entry.Value) || entry.GetChildren().Any())
            {
                throw new ArgumentException("Inbound policy list entries must be nonempty strings.");
            }

            return entry.Value;
        }).ToArray();
    }

    private static void AddAudience(HashSet<string> audiences, string? audience)
    {
        if (audience is not null)
        {
            if (string.IsNullOrWhiteSpace(audience))
            {
                throw new ArgumentException("Audience cannot be empty.");
            }

            audiences.Add(audience);
        }
    }

    private static void ValidateHttpsAddress(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? address)
            || address.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(address.Host)
            || address.UserInfo.Length != 0 || address.Query.Length != 0 || address.Fragment.Length != 0)
        {
            throw new ArgumentException("Inbound authority and instance must be absolute HTTPS URLs.");
        }
    }

    private static void ValidateSupportedSettings(IConfigurationSection section, bool enablePolicyExtensions)
    {
        string? protocols = section["Protocols"];
        if (protocols is not null && protocols != "{}")
        {
            throw new ArgumentException("Protocols must be an object.");
        }

        string[] unsupported =
        [
            "ActorPolicy", "AuthenticationSchemes", "TokenTypes", "ValidAudiences",
            "TokenValidationPolicy", "TokenValidationParameters", "CustomAudienceValidatorName",
            "TokenDecryptionCredentials", "TokenDecryptionCertificates", "Gateway",
            "ValidSubjectApplicationIds", "ValidateSignatureLast", "AllowTokensWithoutOid",
            "EnforceXmsAudGuid", "PrefetchOidcMetadata", "RequestOidcMetadataTimeout",
            "PrefetchOidcMetadataTimeout", "MetadataAutomaticRefreshInterval", "UseDistributedOidcMetadataCache"
        ];
        foreach (string key in unsupported)
        {
            if (enablePolicyExtensions && IsPolicyExtension(key))
            {
                continue;
            }

            if (section.GetSection(key).Exists())
            {
                throw new NotSupportedException($"The inbound setting '{key}' is not supported.");
            }
        }
    }

    private static bool IsPolicyExtension(string key) =>
        key.Equals("AllowTokensWithoutOid", StringComparison.OrdinalIgnoreCase)
        || key.Equals("MetadataAutomaticRefreshInterval", StringComparison.OrdinalIgnoreCase)
        || key.Equals("PrefetchOidcMetadata", StringComparison.OrdinalIgnoreCase)
        || key.Equals("PrefetchOidcMetadataTimeout", StringComparison.OrdinalIgnoreCase)
        || key.Equals("RequestOidcMetadataTimeout", StringComparison.OrdinalIgnoreCase)
        || key.Equals("UseDistributedOidcMetadataCache", StringComparison.OrdinalIgnoreCase);

    private static void ValidatePolicyKeys(IConfigurationSection policy, bool enablePolicyExtensions)
    {
        string[] supported =
        [
            "Label", "ClientId", "Instance", "TenantId", "Authority", "Audience", "Audiences",
            "ValidTenantIds", "ValidApplicationIds", "Protocols", "AllowAudienceTrailingSlashes",
            "AllowAudienceCaseInsensitivity", "AllowKeysFromMultipleCloudInstances"
        ];
        foreach (IConfigurationSection setting in policy.GetChildren())
        {
            if (!supported.Contains(setting.Key, StringComparer.OrdinalIgnoreCase)
                && !(enablePolicyExtensions && IsPolicyExtension(setting.Key)))
            {
                throw new NotSupportedException($"The inbound policy setting '{setting.Key}' is not supported.");
            }
        }
    }
}
