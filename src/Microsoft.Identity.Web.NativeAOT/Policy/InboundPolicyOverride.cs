// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Identity.Web.Policy;

namespace Microsoft.Identity.Web.NativeAOT.Policy;

internal sealed record InboundPolicyOverride(
    string? BasePolicyLabel, string[]? Audiences, string[]? ValidTenantIds, string[]? ValidApplicationIds)
{
    internal static AuthenticationFailureException? SelectPolicies(
        IReadOnlyList<InboundValidationPolicy> policies, IReadOnlyList<InboundPolicyOverride> overrides,
        out IReadOnlyList<InboundValidationPolicy> selected,
        out Dictionary<InboundValidationPolicy, InboundPolicyOverride>? replacements)
    {
        selected = policies;
        replacements = null;
        if (policies.Count == 0 || overrides.Count == 0 || overrides.All(item => string.IsNullOrWhiteSpace(item.BasePolicyLabel)
            && item.Audiences is null && item.ValidTenantIds is null && item.ValidApplicationIds is null))
        {
            return null;
        }

        replacements = new();
        var ordered = new List<InboundValidationPolicy>(overrides.Count);
        foreach (InboundPolicyOverride item in overrides)
        {
            if ((Check(item.Audiences, nameof(Audiences))
                ?? Check(item.ValidTenantIds, nameof(ValidTenantIds))
                ?? Check(item.ValidApplicationIds, nameof(ValidApplicationIds))) is { } error)
            {
                return error;
            }

            if (overrides.Count > 1 && string.IsNullOrWhiteSpace(item.BasePolicyLabel))
            {
                return new("An override without a label applies to every policy and must be the only one supplied.");
            }

            if (string.IsNullOrEmpty(item.BasePolicyLabel))
            {
                foreach (InboundValidationPolicy policy in policies)
                {
                    replacements.Add(policy, item);
                }

                return null;
            }

            var match = policies.FirstOrDefault(policy => policy.Label.Equals(item.BasePolicyLabel, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                return new($"Inbound policy override names base policy label '{item.BasePolicyLabel}', which is not configured.");
            }

            if (!replacements.TryAdd(match, item))
            {
                return new($"Inbound policy overrides name base policy label '{item.BasePolicyLabel}' more than once.");
            }

            ordered.Add(match);
        }

        selected = ordered;
        return null;
    }

    private static AuthenticationFailureException? Check(string[]? values, string name)
    {
        if (values is { Length: 0 })
        {
            return new($"Inbound policy override supplied an empty '{name}' collection. Use null to inherit the configured value.");
        }

        return values?.Any(string.IsNullOrWhiteSpace) == true
            ? new($"Inbound policy override supplied a blank entry in '{name}'.")
            : null;
    }
}
