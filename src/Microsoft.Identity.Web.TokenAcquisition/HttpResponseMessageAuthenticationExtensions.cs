// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Net.Http;
using System.Runtime.CompilerServices;

namespace Microsoft.Identity.Web;

/// <summary>
/// Extension methods for inspecting authentication metadata on responses returned by
/// <see cref="MicrosoftIdentityMessageHandler"/>.
/// </summary>
public static class HttpResponseMessageAuthenticationExtensions
{
    // Keep metadata local to each response without retaining responses or depending on cloned requests.
    private static readonly ConditionalWeakTable<HttpResponseMessage, HttpResponseAuthenticationInfo> s_authenticationInfo = new();

    /// <summary>
    /// Gets authentication metadata recorded for this response.
    /// </summary>
    /// <param name="response">The HTTP response message to inspect.</param>
    /// <returns>
    /// The authentication metadata, or <see langword="null"/> if no authentication metadata was
    /// recorded for this response.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="response"/> is <see langword="null"/>.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Metadata is recorded by <see cref="MicrosoftIdentityMessageHandler"/> when a downstream mTLS certificate
    /// is configured or the authorization header provider supplies token-acquisition metadata, including
    /// unsuccessful HTTP responses. After an authentication retry, the returned metadata describes the final attempt.
    /// If multiple handlers record metadata for the same response, the first recorded information is retained.
    /// </para>
    /// <para>
    /// The returned information is local metadata, not HTTP headers, and remains available
    /// independently of the certificate and request lifetimes. Repeated calls return the same instance.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// using var response = await httpClient.GetAsync("https://api.contoso.com/data");
    /// HttpResponseAuthenticationInfo? authenticationInfo = response.GetIdWebAuthenticationInfo();
    /// string? thumbprint = authenticationInfo?.MtlsCertificateThumbprint256;
    /// </code>
    /// </example>
    public static HttpResponseAuthenticationInfo? GetIdWebAuthenticationInfo(this HttpResponseMessage response)
    {
        if (response is null)
        {
            throw new ArgumentNullException(nameof(response));
        }

        return s_authenticationInfo.TryGetValue(response, out var info) ? info : null;
    }

    internal static void SetAuthenticationInfo(HttpResponseMessage response, HttpResponseAuthenticationInfo info)
    {
        // Preserve the inner handler's metadata when the same response passes through multiple identity handlers.
        s_authenticationInfo.GetValue(response, _ => info);
    }
}
