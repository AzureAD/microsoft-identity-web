// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.Identity.Abstractions;

namespace Microsoft.Identity.Web;

/// <summary>
/// Authentication metadata recorded by <see cref="MicrosoftIdentityMessageHandler"/> for an HTTP response.
/// </summary>
/// <remarks>
/// This information describes the send that produced the response. After an authentication retry,
/// it describes the final attempt. Values are local metadata, not HTTP headers, and remain available
/// independently of the certificate and request lifetimes.
/// </remarks>
public sealed class HttpResponseAuthenticationInfo
{
    /// <summary>
    /// Initializes a new instance of the <see cref="HttpResponseAuthenticationInfo"/> class.
    /// </summary>
    /// <param name="mtlsCertificateThumbprint256">The SHA-256 thumbprint of the certificate configured for the mTLS send.</param>
    /// <param name="tokenAcquisitionMetadata">The metadata for the token acquisition, or <see langword="null"/> when unavailable.</param>
    internal HttpResponseAuthenticationInfo(string? mtlsCertificateThumbprint256, TokenAcquisitionMetadata? tokenAcquisitionMetadata)
    {
        MtlsCertificateThumbprint256 = mtlsCertificateThumbprint256;
        TokenAcquisitionMetadata = tokenAcquisitionMetadata;
    }

    /// <summary>
    /// Gets the SHA-256 thumbprint of the client certificate configured for the mTLS send that produced the response.
    /// </summary>
    /// <value>
    /// The SHA-256 hash of the DER-encoded certificate, formatted as 64 uppercase hexadecimal
    /// characters without separators, or <see langword="null"/> when no downstream mTLS certificate was configured.
    /// </value>
    /// <remarks>
    /// This value identifies the certificate supplied to the mTLS HTTP client factory, not proof that the
    /// server requested or accepted that certificate during TLS negotiation. It uses the same hash as
    /// the <c>x5t#S256</c> token-binding value, but hexadecimal encoding instead of base64url encoding.
    /// </remarks>
    public string? MtlsCertificateThumbprint256 { get; }

    /// <summary>
    /// Gets the token-acquisition metadata for the send that produced the response.
    /// </summary>
    /// <value>
    /// The metadata supplied by the authorization header provider, or <see langword="null"/> for
    /// certificate-only mTLS or when the provider did not supply metadata.
    /// </value>
    /// <remarks>
    /// <see cref="TokenAcquisitionMetadata.CertificateThumbprint256"/> identifies the certificate used
    /// to acquire the token, which can differ from <see cref="MtlsCertificateThumbprint256"/>.
    /// The acquisition certificate thumbprint is <see langword="null"/> for cache hits,
    /// non-certificate authentication, or when the certificate is unknown to the provider.
    /// </remarks>
    public TokenAcquisitionMetadata? TokenAcquisitionMetadata { get; }
}
