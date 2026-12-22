// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public unsafe sealed partial class NativeEntrypointTests
{
    [Fact]
    public void DownstreamInputFailuresCompleteOnceWithOwnedCorrelatedResults()
    {
        // Arrange
        const string correlation = "12345678-1234-1234-1234-123456789012";
        byte[] bytes = Encoding.UTF8.GetBytes(correlation + "\0");
        var state = new DownstreamCompletionState();
        GCHandle handle = GCHandle.Alloc(state);
        delegate* unmanaged<NativeValidationResult*, NativeDownstreamApiInput*, byte*, NativeDownstreamApiResult*> authenticated =
            &Entrypoint.IdWebCallDownstreamApi;
        delegate* unmanaged<NativeDownstreamApiInput*, byte*, NativeDownstreamApiResult*> unauthenticated =
            &Entrypoint.IdWebCallDownstreamApiUnauthenticated;
        delegate* unmanaged<NativeValidationResult*, NativeDownstreamApiInput*, byte*, delegate* unmanaged<NativeDownstreamApiResult*, void*, void>, void*, void> authenticatedAsync =
            &Entrypoint.IdWebCallDownstreamApiAsync;
        delegate* unmanaged<NativeDownstreamApiInput*, byte*, delegate* unmanaged<NativeDownstreamApiResult*, void*, void>, void*, void> unauthenticatedAsync =
            &Entrypoint.IdWebCallDownstreamApiUnauthenticatedAsync;
        delegate* unmanaged<NativeDownstreamApiResult*, void> free = &Entrypoint.IdWebFreeDownstreamApiResult;
        try
        {
            fixed (byte* pointer = bytes)
            {
                NativeDownstreamApiInput input = default;
                input.CorrelationId = pointer;
                byte* scope = null;
                input.Overrides.Scopes = &scope;
                input.Overrides.ScopesCount = -1;

                // Act
                state.Results.Add((IntPtr)authenticated(null, &input, null));
                state.Results.Add((IntPtr)unauthenticated(&input, null));
                authenticatedAsync(null, &input, null, &DownstreamComplete, (void*)GCHandle.ToIntPtr(handle));
                unauthenticatedAsync(&input, null, &DownstreamComplete, (void*)GCHandle.ToIntPtr(handle));

                // Assert
                Assert.Equal(2, state.CallbackCount);
                Assert.Equal(4, state.Results.Count);
                foreach (IntPtr value in state.Results)
                {
                    var result = (NativeDownstreamApiResult*)value;
                    Assert.Equal(400, result->HttpResponseStatusCode);
                    Assert.Equal(correlation, Marshal.PtrToStringUTF8((IntPtr)result->CorrelationId));
                    Assert.True(result->DownstreamApiResult is null);
                }
            }
        }
        finally
        {
            foreach (IntPtr result in state.Results)
            {
                free((NativeDownstreamApiResult*)result);
            }

            handle.Free();
        }
    }

    [UnmanagedCallersOnly]
    private static void DownstreamComplete(NativeDownstreamApiResult* result, void* context)
    {
        var state = (DownstreamCompletionState)GCHandle.FromIntPtr((IntPtr)context).Target!;
        state.CallbackCount++;
        state.Results.Add((IntPtr)result);
    }

    private sealed class DownstreamCompletionState
    {
        internal List<IntPtr> Results { get; } = new();
        internal int CallbackCount { get; set; }
    }

    [Fact]
    public void HeaderInputFailurePreservesCallerCorrelation()
    {
        // Arrange
        const string correlation = "12345678-1234-1234-1234-123456789012";
        byte[] bytes = Encoding.UTF8.GetBytes(correlation + "\0");
        delegate* unmanaged<NativeDownstreamAuthorizationHeaderInput*, byte*, NativeDownstreamAuthorizationHeaderResult*> acquire =
            &Entrypoint.IdWebGetAuthorizationHeaderUnauthenticated;
        delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void> free = &Entrypoint.IdWebFreeDownstreamAuthorizationHeaderResult;
        fixed (byte* pointer = bytes)
        {
            NativeDownstreamAuthorizationHeaderInput input = default;
            input.CorrelationId = pointer;
            byte* scope = null;
            input.Overrides.Scopes = &scope;
            input.Overrides.ScopesCount = -1;

            // Act
            NativeDownstreamAuthorizationHeaderResult* result = acquire(&input, null);
            try
            {
                // Assert
                Assert.Equal(400, result->HttpResponseStatusCode);
                Assert.Equal(correlation, Marshal.PtrToStringUTF8((IntPtr)result->CorrelationId));
            }
            finally
            {
                free(result);
            }
        }
    }
}
