// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Identity.Web.Policy;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Identity.Web.NativeAOT.Policy;

internal static class InboundTokenRestrictions
{
    // Bearer options are shared across requests and the audience delegate has no HttpContext.
    internal static readonly AsyncLocal<IReadOnlyDictionary<InboundValidationPolicy, InboundPolicyOverride>?> Overrides = new();

    internal static string? GetConfigurationError(InboundValidationPolicy policy, JwtBearerOptions options)
    {
        if (policy.MissingPolicyProtocol)
        {
            return "Each named inbound policy must declare or inherit a Bearer protocol.";
        }

        if (policy.ValidTenantIds.Count == 0 && options.Authority is { } authority
            && new Uri(authority).AbsolutePath.Split('/').Any(segment =>
                segment.Equals("common", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("organizations", StringComparison.OrdinalIgnoreCase)))
        {
            return "Multi-tenant authorities require ValidTenantIds or an explicit wildcard.";
        }

        return null;
    }

    internal static void Configure(JwtBearerOptions options, InboundValidationPolicy policy)
    {
        options.TokenValidationParameters.AudienceValidator = (audiences, token, parameters) =>
            ValidateAudience(audiences, token, parameters, Overrides.Value?[policy].Audiences);

        var previous = options.Events.OnAuthenticationFailed;
        options.Events.OnAuthenticationFailed = async context =>
        {
            await previous(context).ConfigureAwait(false);

            // IdentityModel reports JSON decoding and maximum token size failures as ArgumentException.
            if (context.Result is null && context.Exception is ArgumentException malformed
                && (malformed.InnerException is JsonException || malformed.Message.StartsWith("IDX10209:", StringComparison.Ordinal)))
            {
                context.Fail(new SecurityTokenMalformedException("The Bearer token is malformed or oversized.", malformed));
            }
        };
    }

    internal static Exception? CheckToken(InboundValidationPolicy policy, SecurityToken token)
    {
        var restriction = Overrides.Value?[policy];
        var jwt = token as JsonWebToken ?? new JsonWebToken(((JwtSecurityToken)token).RawData);
        bool typeAllowed = !jwt.TryGetPayloadValue("idtyp", out string? type) ? policy.AllowMissingIdTypeClaim : type switch
        {
            "app" => policy.AllowAppTokens,
            "user" => policy.AllowUserTokens,
            _ => false,
        };
        if (!typeAllowed)
        {
            return new AuthenticationFailureException("The idtyp claim does not satisfy the Bearer access-token type policy.");
        }

        if (!policy.AllowTokensWithoutOid
            && (!jwt.TryGetPayloadValue("oid", out string? objectId) || string.IsNullOrWhiteSpace(objectId)))
        {
            return new AuthenticationFailureException("A nonempty oid claim is required.");
        }

        if (jwt.TryGetPayloadValue("tid", out object? tenant) && tenant is not string)
        {
            return new SecurityTokenInvalidIssuerException("The tenant identifier must be a string.");
        }

        var tenants = restriction?.ValidTenantIds ?? policy.ValidTenantIds;
        if (tenant is not string id || string.IsNullOrWhiteSpace(id) || (tenants.Count != 0 && !Matches(tenants, id)))
        {
            return new AuthenticationFailureException("The token tenant does not satisfy ValidTenantIds.");
        }

        var callers = restriction?.ValidApplicationIds ?? policy.ValidApplicationIds;
        if (callers.Count != 0)
        {
            if ((!jwt.TryGetPayloadValue("azp", out string? caller) && !jwt.TryGetPayloadValue("appid", out caller))
                || caller is null || !Matches(callers, caller))
            {
                return new AuthenticationFailureException("The calling application does not satisfy ValidApplicationIds.");
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var claim in jwt.Claims)
        {
            if (claim.Type is ("oid" or "appid" or "azp" or "idtyp" or "tid") && !seen.Add(claim.Type))
            {
                return new AuthenticationFailureException("Multiple values for a single identity claim are not supported.");
            }
        }

        return null;
    }

    private static bool Matches(IReadOnlyList<string> values, string id) =>
        values.Contains("*", StringComparer.Ordinal) || values.Contains(id, StringComparer.OrdinalIgnoreCase);

    private static bool ValidateAudience(IEnumerable<string> audiences, SecurityToken token,
        TokenValidationParameters parameters, string[]? requested)
    {
        var effective = parameters.Clone();
        effective.AudienceValidator = null;
        if (requested is not null)
        {
            effective.ValidAudience = null;
            effective.ValidAudiences = requested;
        }

        if (effective.ValidAudiences?.Any(value => value.StartsWith("https://*.", StringComparison.OrdinalIgnoreCase)) == true)
        {
            audiences = WithWildcardCandidates(audiences);
        }

        Microsoft.IdentityModel.Tokens.Validators.ValidateAudience(audiences, token, effective);
        return true;
    }

    private static IEnumerable<string> WithWildcardCandidates(IEnumerable<string> audiences)
    {
        // Let IdentityModel compare the suffix, path, case and trailing slash using the policy's flags.
        const string Prefix = "https://";
        foreach (string audience in audiences)
        {
            yield return audience;
            if (!audience.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int end = audience.IndexOfAny(['.', '/', '?', '#', '@', ':', '\\'], Prefix.Length);
            if (end > Prefix.Length && audience[end] == '.')
            {
                yield return string.Concat(audience.AsSpan(0, Prefix.Length), "*", audience.AsSpan(end));
            }
        }
    }
}
