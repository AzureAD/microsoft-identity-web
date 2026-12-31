// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Primitives;
using Microsoft.Identity.Web.NativeAOT.Policy;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeValidationRequest(string correlationId)
{
    internal Dictionary<string, StringValues> Headers { get; } = new();
    internal string? OriginalUri { get; private set; }
    internal string? OriginalMethod { get; private set; }
    internal string CorrelationId { get; } = correlationId;
    internal InboundPolicyOverride[] PolicyOverrides { get; private set; } = [];

    internal static unsafe NativeValidationRequest Read(NativeValidationInput* input, out string correlationId)
    {
        correlationId = Guid.NewGuid().ToString("D");
        NativeValidationInput value = input is null ? default : *input;
        string? suppliedCorrelation = NativeMarshalling.ReadText(value.IdWebCorrelationId);
        if (!string.IsNullOrEmpty(suppliedCorrelation))
        {
            correlationId = suppliedCorrelation;
        }

        var request = new NativeValidationRequest(correlationId);
        if (value.InboundPolicyOverrides is not null && value.InboundPolicyOverridesCount != 0)
        {
            request.PolicyOverrides = new InboundPolicyOverride[value.InboundPolicyOverridesCount];
            for (int i = 0; i < request.PolicyOverrides.Length; i++)
            {
                NativeInboundPolicyOverride item = value.InboundPolicyOverrides[i];
                request.PolicyOverrides[i] = new InboundPolicyOverride(
                    NativeMarshalling.ReadText(item.BasePolicyLabel),
                    NativeMarshalling.ReadList(item.Audiences, item.AudiencesCount),
                    NativeMarshalling.ReadList(item.ValidTenantIds, item.ValidTenantIdsCount),
                    NativeMarshalling.ReadList(item.ValidApplicationIds, item.ValidApplicationIdsCount));
            }
        }

        request.AddHeader("Authorization", NativeMarshalling.ReadText(value.AuthorizationHeader));
        request.AddHeader("X-Forwarded-For", NativeMarshalling.ReadText(value.XForwardedForHeader));
        request.OriginalUri = NativeMarshalling.ReadText(value.OriginalUriHeader);
        request.OriginalMethod = NativeMarshalling.ReadText(value.OriginalMethodHeader);
        if (value.AdditionalHeaderValues is not null && value.AdditionalHeaderValuesCount != 0)
        {
            var headers = new (string? Name, string? Value)[value.AdditionalHeaderValuesCount];
            for (int i = 0; i < headers.Length; i++)
            {
                NativeRequestHeader header = value.AdditionalHeaderValues[i];
                headers[i] = (NativeMarshalling.ReadText(header.Name), NativeMarshalling.ReadText(header.Value));
            }

            foreach (var header in headers)
            {
                if (header.Name is not null)
                {
                    request.Headers[header.Name] = header.Value is null ? StringValues.Empty : new StringValues(header.Value);
                }
            }
        }

        return request;
    }

    private void AddHeader(string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            Headers[name] = value;
        }
    }
}
