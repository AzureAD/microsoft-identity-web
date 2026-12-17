// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Threading.Tasks;
using Microsoft.Identity.Client;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeClientSignedAssertion(string assertion) : ClientAssertionProviderBase
{
    protected override Task<ClientAssertion> GetClientAssertionAsync(AssertionRequestOptions? assertionRequestOptions)
    {
        return Task.FromResult(new ClientAssertion(assertion, new JsonWebToken(assertion).ValidTo));
    }
}
