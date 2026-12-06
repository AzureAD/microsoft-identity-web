// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Threading;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeRuntimeLease(NativeEnvironment environment) : IDisposable
{
    private NativeEnvironment? _environment = environment;

    public void Dispose()
    {
        Interlocked.Exchange(ref _environment, null)?.Release();
    }
}
