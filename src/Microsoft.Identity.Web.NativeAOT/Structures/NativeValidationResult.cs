// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Runtime.InteropServices;

namespace Microsoft.Identity.Web.NativeAOT;

/// <summary>
/// An owned validation outcome, or a borrowed host-authenticated context supplied to acquisition.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeValidationResult
{
    /// <summary>
    /// Validation HTTP status, or the host's preceding authentication status when used for acquisition.
    /// </summary>
    public int HttpResponseStatusCode;

    /// <summary>
    /// Optional preceding host correlation GUID; used only when caller correlation is omitted or blank.
    /// </summary>
    public byte* CorrelationId;

    /// <summary>
    /// Optional zero-terminated UTF-8 description of the host's authentication error.
    /// </summary>
    public byte* ErrorDescription;

    /// <summary>
    /// Optional zero-terminated UTF-8 WWW-Authenticate header from the host's authentication operation.
    /// </summary>
    public byte* WWWAuthenticate;

    /// <summary>
    /// Validated subject token on success, or a host-authenticated compact JWT borrowed by acquisition.
    /// Acquisition parses this token but does not authenticate it.
    /// </summary>
    public byte* SubjectToken;

    /// <summary>
    /// Optional zero-terminated UTF-8 subject token type supplied by the host.
    /// </summary>
    public byte* SubjectTokenType;

    /// <summary>
    /// Reserved; must be null.
    /// </summary>
    public byte* Reserved1;

    /// <summary>
    /// Reserved; must be null.
    /// </summary>
    public byte* Reserved2;

    /// <summary>
    /// Zero-terminated UTF-8 authentication scheme, or null when unavailable.
    /// </summary>
    public byte* AuthenticationScheme;

    /// <summary>
    /// Subject claims, or null when unavailable.
    /// </summary>
    public NativeClaim* SubjectClaims;

    /// <summary>
    /// Subject claim count.
    /// </summary>
    public uint SubjectClaimsCount;

    /// <summary>
    /// Reserved opaque pointer; must be null.
    /// </summary>
    public void* Reserved6;

    /// <summary>
    /// Reserved; must be zero.
    /// </summary>
    public uint Reserved7;

    /// <summary>
    /// Reserved; must be null.
    /// </summary>
    public byte* Reserved8;

    /// <summary>
    /// Reserved opaque pointer; must be null.
    /// </summary>
    public void* Reserved9;

    /// <summary>
    /// Reserved opaque pointer; must be null.
    /// </summary>
    public void* Reserved10;

    /// <summary>
    /// Reserved; must be zero.
    /// </summary>
    public uint Reserved11;

    /// <summary>
    /// Reserved opaque pointer; must be null.
    /// </summary>
    public void* Reserved12;

    /// <summary>
    /// Error entries, or null when unavailable.
    /// </summary>
    public NativeErrorEntry* Errors;

    /// <summary>
    /// Error entry count.
    /// </summary>
    public uint ErrorCount;
}
