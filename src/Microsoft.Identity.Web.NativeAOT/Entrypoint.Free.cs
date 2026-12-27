// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Runtime.InteropServices;

namespace Microsoft.Identity.Web.NativeAOT;

public static unsafe partial class Entrypoint
{
    /// <summary>
    /// Releases an owned validation result; a null pointer is permitted.
    /// </summary>
    /// <param name="validationResult">Owned result to release exactly once.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebFreeValidationResult))]
    public static void IdWebFreeValidationResult(NativeValidationResult* validationResult)
    {
        FreeResult(validationResult);
    }

    /// <summary>
    /// Releases an owned authorization header result; a null pointer is permitted.
    /// </summary>
    /// <param name="authorizationHeaderResult">Owned result to release exactly once.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebFreeDownstreamAuthorizationHeaderResult))]
    public static void IdWebFreeDownstreamAuthorizationHeaderResult(NativeDownstreamAuthorizationHeaderResult* authorizationHeaderResult)
    {
        FreeResult(authorizationHeaderResult);
    }

    /// <summary>
    /// Releases an owned downstream call result; a null pointer is permitted.
    /// </summary>
    /// <param name="downstreamApiResult">Owned result to release exactly once.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebFreeDownstreamApiResult))]
    public static void IdWebFreeDownstreamApiResult(NativeDownstreamApiResult* downstreamApiResult)
    {
        FreeResult(downstreamApiResult);
    }

    /// <summary>
    /// Releases an owned control result; a null pointer is permitted.
    /// </summary>
    /// <param name="controlResult">Owned result to release exactly once.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebFreeControlResult))]
    public static void IdWebFreeControlResult(NativeControlResult* controlResult)
    {
        FreeResult(controlResult);
    }

    /// <summary>
    /// Releases an owned log message context; a null pointer is permitted.
    /// </summary>
    /// <param name="callbackContext">Owned context to release exactly once.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebFreeLogMessageCallbackContext))]
    public static void IdWebFreeLogMessageCallbackContext(NativeLogMessageCallbackContext* callbackContext)
    {
        FreeResult(callbackContext);
    }

    private static void FreeResult<T>(T* result) where T : unmanaged
    {
        try
        {
            NativeMarshalling.FreeResult(result);
        }
        catch (Exception)
        {
            s_logging.BoundaryFailure("Native result release failed.");
        }
    }
}
