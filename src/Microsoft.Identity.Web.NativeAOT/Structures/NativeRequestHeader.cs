// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Runtime.InteropServices;

namespace Microsoft.Identity.Web.NativeAOT;

/// <summary>
/// A request header entity.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeRequestHeader
{
    /// <summary>
    /// Header name as a zero-terminated UTF-8 string.
    /// </summary>
    public byte* Name;

    /// <summary>
    /// Header value as a zero-terminated UTF-8 string.
    /// </summary>
    public byte* Value;
}
