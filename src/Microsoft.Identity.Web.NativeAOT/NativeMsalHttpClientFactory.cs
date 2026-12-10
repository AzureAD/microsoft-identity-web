// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Identity.Client;

namespace Microsoft.Identity.Web.NativeAOT;

// This adapter borrows the managed process-wide mTLS pool. It must not be disposable:
// environment retirement must not clear clients still used by another environment.
internal sealed class NativeMsalHttpClientFactory : IMsalMtlsHttpClientFactory
{
    private readonly MsalMtlsHttpClientFactory _factory;

    public NativeMsalHttpClientFactory(IHttpClientFactory httpClientFactory)
    {
        _factory = new MsalMtlsHttpClientFactory(httpClientFactory);
    }

    public HttpClient GetHttpClient() => _factory.GetHttpClient();

    public HttpClient GetHttpClient(X509Certificate2 certificate) => _factory.GetHttpClient(certificate);
}
