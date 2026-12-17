// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Runtime.InteropServices;

namespace Microsoft.Identity.Web.NativeAOT;

/// <summary>
/// Owned native log message transferred to a host callback.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeLogMessageCallbackContext
{
    /// <summary>
    /// Zero-terminated UTF-8 facade or managed SDK diagnostic text stored in the context allocation.
    /// Classified SDK values are redacted; unclassified text may still contain sensitive data.
    /// </summary>
    public byte* Message;

    /// <summary>
    /// Numeric diagnostic severity matching <see cref="NativeLogLevel"/>; <see cref="NativeLogLevel.None"/> is never emitted.
    /// </summary>
    public int Level;
}
