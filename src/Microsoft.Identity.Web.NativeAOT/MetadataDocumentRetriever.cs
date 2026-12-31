// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.IdentityModel.Protocols;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class MetadataDocumentRetriever(HttpClient client) : IDocumentRetriever
{
    public async Task<string> GetDocumentAsync(string address, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("OIDC discovery and signing keys require HTTPS.");
        }

        // Network failures and retryable status codes share a single retry per document.
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await client.GetAsync(uri, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException error) when (attempt == 1
                && error.StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.ServiceUnavailable)
            {
                continue;
            }
        }
    }
}
