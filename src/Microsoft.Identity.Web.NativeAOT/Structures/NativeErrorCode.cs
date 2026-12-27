// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.Identity.Web.NativeAOT;

/// <summary>
/// An error code enumeration.
/// </summary>
public enum NativeErrorCode
{
    /// <summary>
    /// No error.
    /// </summary>
    None = 0,

    /// <summary>
    /// An error not represented by another value.
    /// </summary>
    Other = 1,

    /// <summary>
    /// The token is not yet valid.
    /// </summary>
    TokenNotYetValid = 2,

    /// <summary>
    /// The token has expired.
    /// </summary>
    TokenExpired = 3,

    /// <summary>
    /// The token has no required expiration time.
    /// </summary>
    MissingExpirationTime = 4,

    /// <summary>
    /// The not-before time is after the expiration time.
    /// </summary>
    NotBeforeAfterExpires = 5,

    /// <summary>
    /// The token audience is not accepted.
    /// </summary>
    InvalidAudience = 6,

    /// <summary>
    /// The token issuer is not accepted.
    /// </summary>
    InvalidIssuer = 7,

    /// <summary>
    /// The token signature is invalid.
    /// </summary>
    InvalidSignature = 8,

    /// <summary>
    /// The token format is invalid.
    /// </summary>
    InvalidTokenFormat = 9,

    /// <summary>
    /// The token signing key is absent from metadata.
    /// </summary>
    MissingSigningToken = 10,

    /// <summary>
    /// The certificate chain is untrusted; reserved for certificate validation scenarios.
    /// </summary>
    CertificateUntrustedChain = 11,

    /// <summary>
    /// An unknown certificate error; reserved for certificate validation scenarios.
    /// </summary>
    CertificateUnknown = 12,

    /// <summary>
    /// The certificate has expired; reserved for certificate validation scenarios.
    /// </summary>
    CertificateExpired = 13,

    /// <summary>
    /// The certificate is not yet valid; reserved for certificate validation scenarios.
    /// </summary>
    CertificateNotYetValid = 14,

    /// <summary>
    /// The certificate is denied; reserved for certificate validation scenarios.
    /// </summary>
    CertificateDenied = 15,

    /// <summary>
    /// The certificate subject is invalid; reserved for certificate validation scenarios.
    /// </summary>
    CertificateInvalidSubject = 16,
}
