// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Runtime.InteropServices;

namespace Microsoft.Identity.Web.NativeAOT;

/// <summary>
/// A request-local narrowing of a configured inbound policy.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeInboundPolicyOverride
{
    /// <summary>
    /// Optional policy label as a zero-terminated UTF-8 string. An unlabeled entry narrows all selected policies and must be the only entry.
    /// </summary>
    public byte* BasePolicyLabel;

    /// <summary>
    /// Accepted audiences as zero-terminated UTF-8 strings; null inherits the configured value.
    /// </summary>
    public byte** Audiences;

    /// <summary>
    /// Audience count. A non-null array with a zero count is invalid.
    /// </summary>
    public uint AudiencesCount;

    /// <summary>
    /// Accepted tenant IDs as zero-terminated UTF-8 strings; null inherits the configured value.
    /// </summary>
    public byte** ValidTenantIds;

    /// <summary>
    /// Tenant ID count. A non-null array with a zero count is invalid.
    /// </summary>
    public uint ValidTenantIdsCount;

    /// <summary>
    /// Accepted calling application IDs as zero-terminated UTF-8 strings; null inherits the configured value.
    /// </summary>
    public byte** ValidApplicationIds;

    /// <summary>
    /// Application ID count. A non-null array with a zero count is invalid.
    /// </summary>
    public uint ValidApplicationIdsCount;
}
