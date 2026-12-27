// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Runtime.InteropServices;

namespace Microsoft.Identity.Web.NativeAOT;

/// <summary>
/// A claim entity.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeClaim
{
    /// <summary>
    /// Original JWT claim name as a zero-terminated UTF-8 string.
    /// </summary>
    public byte* Name;

    /// <summary>
    /// Claim value; repeated claims are represented by separate entries.
    /// </summary>
    public byte* Value;
}
