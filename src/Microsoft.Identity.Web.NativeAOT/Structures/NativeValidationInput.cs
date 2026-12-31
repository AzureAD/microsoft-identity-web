// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Runtime.InteropServices;

namespace Microsoft.Identity.Web.NativeAOT;

/// <summary>
/// A validation input entity.
/// </summary>
/// <remarks>
/// Initialize every field.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeValidationInput
{
    /// <summary>
    /// Incoming Authorization header as a zero-terminated UTF-8 string, including the protocol prefix.
    /// </summary>
    public byte* AuthorizationHeader;

    /// <summary>
    /// Optional X-Forwarded-For header as a zero-terminated UTF-8 string.
    /// </summary>
    public byte* XForwardedForHeader;

    /// <summary>
    /// Optional original request URI as a zero-terminated UTF-8 string; its presence does not enable proof-of-possession validation.
    /// </summary>
    public byte* OriginalUriHeader;

    /// <summary>
    /// Optional original HTTP method as a zero-terminated UTF-8 string.
    /// </summary>
    public byte* OriginalMethodHeader;

    /// <summary>
    /// Optional request correlation ID as a zero-terminated UTF-8 string.
    /// </summary>
    public byte* IdWebCorrelationId;

    /// <summary>
    /// Optional array of additional headers.
    /// </summary>
    public NativeRequestHeader* AdditionalHeaderValues;

    /// <summary>
    /// Additional header count.
    /// </summary>
    public uint AdditionalHeaderValuesCount;

    /// <summary>
    /// Optional trusted host policy overrides in evaluation order; null or a zero count means no override.
    /// </summary>
    public NativeInboundPolicyOverride* InboundPolicyOverrides;

    /// <summary>
    /// Inbound-policy override count.
    /// </summary>
    public uint InboundPolicyOverridesCount;
}
