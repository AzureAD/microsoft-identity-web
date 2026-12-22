// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public unsafe sealed class NativeEntrypointTests
{
    [Fact]
    public void MissingCompletionCallbacksAreContainedAndLogged()
    {
        // Arrange
        var messages = new List<IntPtr>();
        GCHandle handle = GCHandle.Alloc(messages);
        delegate* unmanaged<delegate* unmanaged<NativeLogMessageCallbackContext*, void*, void>, void*, NativeControlResult*> assign =
            &Entrypoint.IdWebAssignLogMessageCallback;
        delegate* unmanaged<NativeControlResult*> unassign = &Entrypoint.IdWebUnassignLogMessageCallback;
        delegate* unmanaged<NativeValidationResult*, NativeDownstreamAuthorizationHeaderInput*, byte*, delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void*, void>, void*, void> header =
            &Entrypoint.IdWebGetAuthorizationHeaderAsync;
        delegate* unmanaged<NativeDownstreamAuthorizationHeaderInput*, byte*, delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void*, void>, void*, void> appHeader =
            &Entrypoint.IdWebGetAuthorizationHeaderUnauthenticatedAsync;
        delegate* unmanaged<NativeValidationResult*, NativeDownstreamApiInput*, byte*, delegate* unmanaged<NativeDownstreamApiResult*, void*, void>, void*, void> downstream =
            &Entrypoint.IdWebCallDownstreamApiAsync;
        delegate* unmanaged<NativeDownstreamApiInput*, byte*, delegate* unmanaged<NativeDownstreamApiResult*, void*, void>, void*, void> appDownstream =
            &Entrypoint.IdWebCallDownstreamApiUnauthenticatedAsync;
        delegate* unmanaged<NativeValidationInput*, delegate* unmanaged<NativeValidationResult*, void*, void>, void*, void> validate =
            &Entrypoint.IdWebValidateAsync;
        delegate* unmanaged<uint, delegate* unmanaged<NativeControlResult*, void*, void>, void*, void> prefetch =
            &Entrypoint.IdWebPrefetchOpenIdConfigurationAsync;
        delegate* unmanaged<NativeLogMessageCallbackContext*, void> freeLog = &Entrypoint.IdWebFreeLogMessageCallbackContext;
        try
        {
            AssertControl(unassign(), 0);
            AssertControl(assign(&CollectLog, (void*)GCHandle.ToIntPtr(handle)), 0);

            // Act
            header(null, null, null, null, null);
            appHeader(null, null, null, null);
            downstream(null, null, null, null, null);
            appDownstream(null, null, null, null);
            validate(null, null, null);
            prefetch(1, null, null);

            // Assert
            Assert.Equal(6, messages.Count);
            foreach (IntPtr pointer in messages)
            {
                Assert.Equal((int)NativeLogLevel.Error, ((NativeLogMessageCallbackContext*)pointer)->Level);
            }
        }
        finally
        {
            AssertControl(unassign(), 0);
            foreach (IntPtr pointer in messages)
            {
                freeLog((NativeLogMessageCallbackContext*)pointer);
            }

            handle.Free();
        }
    }

    [UnmanagedCallersOnly]
    private static void CollectLog(NativeLogMessageCallbackContext* message, void* context)
    {
        var messages = (List<IntPtr>)GCHandle.FromIntPtr((IntPtr)context).Target!;
        messages.Add((IntPtr)message);
    }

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

    [Theory]
    [InlineData(null, null)]
    [InlineData("[]", null)]
    [InlineData("{", null)]
    [InlineData("{}", null)]
    [InlineData("""{"AzureAd":{"ClientId":"no-credentials"}}""", null)]
    [InlineData("""{"AzureAd":{"ManagedIdentity":{}}}""", "Missing")]
    [InlineData("""{"AzureAd":{"ManagedIdentity":{}}}""", "")]
    [InlineData("""{"AzureAd":{"ManagedIdentity":{}},"TokenCache":{"Memory":{"SizeLimit":-1}}}""", null)]
    [InlineData("""{"AzureAd":{"ManagedIdentity":{}},"TokenCache":{"Memory":{"CompactionPercentage":1.1}}}""", null)]
    [InlineData("""{"AzureAd":{"ManagedIdentity":{}},"TokenCache":{"Memory":{"TrackStatistics":"invalid"}}}""", null)]
    [InlineData("""{"AzureAd":{"ManagedIdentity":{}},"TokenCache":{"Memory":{"ExpirationScanFrequency":"invalid"}}}""", null)]
    public void ConfigurationErrorsReturnOwnedRedactedResults(string? json, string? section)
    {
        // Arrange
        byte[]? configuration = json is null ? null : Encoding.UTF8.GetBytes(json + "\0");
        byte[]? name = section is null ? null : Encoding.UTF8.GetBytes(section + "\0");
        delegate* unmanaged<byte*, byte*, NativeControlResult*> configure = &Entrypoint.IdWebConfigure;
        delegate* unmanaged<NativeControlResult*, void> free = &Entrypoint.IdWebFreeControlResult;

        // Act
        fixed (byte* configurationPointer = configuration)
        fixed (byte* sectionPointer = name)
        {
            NativeControlResult* result = configure(configurationPointer, sectionPointer);
            try
            {
                // Assert
                Assert.Equal(100, result->ErrorCode);
                Assert.Equal("Invalid or unsupported application configuration.", Marshal.PtrToStringUTF8((IntPtr)result->ErrorDescription));
            }
            finally
            {
                free(result);
            }
        }
    }

    [Theory]
    [InlineData(2 * 1024 * 1024, 0)]
    [InlineData(0, 2 * 1024)]
    public void ConfigurationAcceptsLargeJsonAndSectionNames(int paddingLength, int sectionLength)
    {
        // Arrange
        delegate* unmanaged<byte*, byte*, NativeControlResult*> configure = &Entrypoint.IdWebConfigure;
        string section = sectionLength == 0 ? "AzureAd" : new string('s', sectionLength);
        byte[] configuration = Encoding.UTF8.GetBytes(
            "{\"" + section + "\":{\"ManagedIdentity\":{}},\"Padding\":\"" + new string('x', paddingLength) + "\"}\0");
        byte[]? name = sectionLength == 0 ? null : Encoding.UTF8.GetBytes(section + "\0");

        // Act and assert
        fixed (byte* configurationPointer = configuration)
        fixed (byte* sectionPointer = name)
        {
            AssertControl(configure(configurationPointer, sectionPointer), 0);
        }
    }

    [Fact]
    public void ConfigurationUsesRuntimeUtf8ReplacementBehavior()
    {
        // Arrange
        delegate* unmanaged<byte*, byte*, NativeControlResult*> configure = &Entrypoint.IdWebConfigure;
        byte[] configuration = Encoding.UTF8.GetBytes("""{"AzureAd":{"ManagedIdentity":{}},"Label":"x"}""" + "\0");
        configuration[Array.IndexOf(configuration, (byte)'x')] = 0xFF;

        // Act and assert
        fixed (byte* pointer = configuration)
        {
            AssertControl(configure(pointer, null), 0);
        }
    }

    [Fact]
    public void CallbackOwnsRecursiveMessagesAfterUnassignmentAndReentrantControlsFail()
    {
        // Arrange
        delegate* unmanaged<delegate* unmanaged<NativeLogMessageCallbackContext*, void*, void>, void*, NativeControlResult*> assign =
            &Entrypoint.IdWebAssignLogMessageCallback;
        delegate* unmanaged<NativeControlResult*> unassign = &Entrypoint.IdWebUnassignLogMessageCallback;
        delegate* unmanaged<NativeControlResult*, void> free = &Entrypoint.IdWebFreeControlResult;
        delegate* unmanaged<NativeLogMessageCallbackContext*, void> freeLog = &Entrypoint.IdWebFreeLogMessageCallbackContext;
        var state = new CallbackState();
        GCHandle handle = GCHandle.Alloc(state);
        try
        {
            AssertControl(unassign(), 0);
            AssertControl(assign(null, null), 200);
            AssertControl(assign(&Callback, (void*)GCHandle.ToIntPtr(handle)), 0);
            AssertControl(assign(&Callback, null), 200);
            byte[] configuration = Encoding.UTF8.GetBytes("""{"AzureAd":{"ManagedIdentity":{}}}""" + "\0");
            delegate* unmanaged<byte*, byte*, NativeControlResult*> configure = &Entrypoint.IdWebConfigure;

            // Act
            fixed (byte* pointer = configuration)
            {
                AssertControl(configure(pointer, null), 0);
                AssertControl(unassign(), 0);
                AssertControl(unassign(), 0);
                AssertControl(configure(pointer, null), 0);
            }

            // Assert
            Assert.Equal(2, state.Messages.Count);
            NativeLogMessageCallbackContext* message = (NativeLogMessageCallbackContext*)state.Messages[0];
            Assert.Equal("Configuration succeeded.", Marshal.PtrToStringUTF8((IntPtr)message->Message));
            Assert.Equal((int)NativeLogLevel.Information, message->Level);
            NativeLogMessageCallbackContext* nestedMessage = (NativeLogMessageCallbackContext*)state.Messages[1];
            Assert.Equal("Configuration failed.", Marshal.PtrToStringUTF8((IntPtr)nestedMessage->Message));
            Assert.Equal((int)NativeLogLevel.Error, nestedMessage->Level);
            Assert.Equal(200, state.ReentrantError);
            Assert.Equal(100, state.NestedConfigurationError);
        }
        finally
        {
            free(unassign());
            foreach (IntPtr message in state.Messages)
            {
                freeLog((NativeLogMessageCallbackContext*)message);
            }

            handle.Free();
        }
    }

    private static void AssertControl(NativeControlResult* result, int expected)
    {
        delegate* unmanaged<NativeControlResult*, void> free = &Entrypoint.IdWebFreeControlResult;
        try
        {
            Assert.Equal(expected, result->ErrorCode);
            if (expected == 0)
            {
                Assert.True(result->ErrorDescription is null);
            }
        }
        finally
        {
            free(result);
        }
    }

    [UnmanagedCallersOnly]
    private static void Callback(NativeLogMessageCallbackContext* message, void* context)
    {
        var state = (CallbackState)GCHandle.FromIntPtr((IntPtr)context).Target!;
        state.Messages.Add((IntPtr)message);
        if (state.Messages.Count != 1)
        {
            return;
        }

        delegate* unmanaged<NativeControlResult*> unassign = &Entrypoint.IdWebUnassignLogMessageCallback;
        delegate* unmanaged<NativeControlResult*, void> free = &Entrypoint.IdWebFreeControlResult;
        NativeControlResult* result = unassign();
        state.ReentrantError = result->ErrorCode;
        free(result);
        byte[] configuration = Encoding.UTF8.GetBytes("not-json\0");
        delegate* unmanaged<byte*, byte*, NativeControlResult*> configure = &Entrypoint.IdWebConfigure;
        fixed (byte* pointer = configuration)
        {
            NativeControlResult* nestedResult = configure(pointer, null);
            state.NestedConfigurationError = nestedResult->ErrorCode;
            free(nestedResult);
        }
    }

    private sealed class CallbackState
    {
        internal List<IntPtr> Messages { get; } = new();
        internal int ReentrantError { get; set; }
        internal int NestedConfigurationError { get; set; }
    }
}
