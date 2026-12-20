// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Runtime.InteropServices;

namespace Microsoft.Identity.Web.NativeAOT;

/// <summary>
/// An error entry entity.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeErrorEntry
{
    /// <summary>
    /// Optional zero-terminated UTF-8 error identifier, such as an IDX code.
    /// </summary>
    public byte* ErrorType;

    /// <summary>
    /// Error category represented by <see cref="NativeErrorCode"/>.
    /// </summary>
    public int ErrorCode;

    /// <summary>
    /// Optional zero-terminated UTF-8 detail differing from the result's error description.
    /// </summary>
    public byte* ErrorMessage;
}
