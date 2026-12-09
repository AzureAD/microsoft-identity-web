// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Identity.Abstractions;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeClientAssertionProvider : ICustomSignedAssertionProvider
{
    internal static readonly AsyncLocal<string?> Assertion = new();

    public string Name => "NativePerRequestClientAssertion";
    public CredentialSource CredentialSource => CredentialSource.CustomSignedAssertion;

    public Task LoadIfNeededAsync(CredentialDescription credentialDescription, CredentialSourceLoaderParameters? parameters)
    {
        string assertion = Assertion.Value ?? throw new InvalidOperationException("A signed client assertion is required for this request.");
        credentialDescription.CachedValue = new NativeClientSignedAssertion(assertion);
        return Task.CompletedTask;
    }
}
