// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeRuntime(NativeLogCallbacks logging)
{
    private readonly object _configureLock = new();
    private NativeEnvironment? _environment;

    internal NativeEnvironment Environment => Volatile.Read(ref _environment)
        ?? throw new InvalidOperationException("Configure the native library first.");

    internal void Configure(string json, string sectionName)
    {
        var replacement = new NativeEnvironment(json, sectionName, logging);
        NativeEnvironment? previous;

        lock (_configureLock)
        {
            previous = _environment;
            _environment = replacement;
        }

        if (previous is not null)
        {
            _ = Task.Run(() => RetireEnvironmentAsync(previous));
        }
    }

    private async Task RetireEnvironmentAsync(NativeEnvironment environment)
    {
        await Task.Delay(TimeSpan.FromMinutes(15)).ConfigureAwait(false);
        try
        {
            environment.Dispose();
        }
        catch (Exception)
        {
            logging.EnvironmentDisposalFailed();
        }
    }
}
