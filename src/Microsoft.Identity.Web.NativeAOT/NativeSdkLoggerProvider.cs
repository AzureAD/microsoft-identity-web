// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeSdkLoggerProvider(NativeLogCallbacks logging) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new NativeSdkLogger(logging, categoryName);

    public void Dispose()
    {
        // Registration belongs to the process, not to an individual configuration.
    }
}
