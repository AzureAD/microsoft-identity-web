// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Net.Http;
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

    internal NativeControlErrorCode Configure(string json, string sectionName)
    {
        return Configure(json, sectionName, null);
    }

    internal NativeControlErrorCode Configure(string json, string sectionName, Func<HttpMessageHandler>? metadataHandler)
    {
        var replacement = new NativeEnvironment(json, sectionName, logging, metadataHandler);
        var result = NativeControlErrorCode.Success;
        try
        {
            if (replacement.PrefetchTimeout is { } seconds && replacement.TryRetain())
            {
                result = NativeValidationMetadata.PrefetchAsync(replacement, new NativeRuntimeLease(replacement), seconds)
                    .GetAwaiter().GetResult();
            }
        }
        catch
        {
            replacement.Release();
            throw;
        }

        // A valid environment can retrieve metadata on demand even when startup prefetch fails.
        Interlocked.Exchange(ref _environment, replacement)?.Release();
        return result;
    }
}
