// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Threading;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeRuntime(NativeLogCallbacks logging)
{
    private NativeEnvironment? _environment;

    internal NativeEnvironment Environment
    {
        get
        {
            return Volatile.Read(ref _environment)
                ?? throw new InvalidOperationException("Configure the native library first.");
        }
    }

    internal IDisposable Acquire(out NativeEnvironment environment)
    {
        while (true)
        {
            NativeEnvironment selected = Volatile.Read(ref _environment)
                ?? throw new InvalidOperationException("Configure the native library first.");
            if (selected.TryRetain())
            {
                environment = selected;
                return new NativeRuntimeLease(selected);
            }
        }
    }

    internal void Configure(string json, string sectionName)
    {
        var replacement = new NativeEnvironment(json, sectionName, logging);
        Interlocked.Exchange(ref _environment, replacement)?.Release();
    }
}
