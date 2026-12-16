// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Microsoft.Identity.Web.NativeAOT;

/// <summary>
/// Unmanaged entry points for acquisition, downstream calls, configuration and result ownership.
/// </summary>
/// <remarks>
/// These methods cannot be called directly from managed code. Invoke them from native code
/// or through unmanaged function pointers.
/// </remarks>
public static unsafe partial class Entrypoint
{
    /// <summary>
    /// Entry point for authorization header acquisition with a host-supplied user context.
    /// </summary>
    /// <param name="validationResult">Borrowed host authentication context containing the subject token.</param>
    /// <param name="downstreamApiInput">Borrowed per-request header acquisition overrides.</param>
    /// <param name="downstreamApiName">Borrowed zero-terminated UTF-8 service name.</param>
    /// <returns>An owned result released with <see cref="IdWebFreeDownstreamAuthorizationHeaderResult"/>.</returns>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebGetAuthorizationHeader))]
    public static NativeDownstreamAuthorizationHeaderResult* IdWebGetAuthorizationHeader(
        NativeValidationResult* validationResult, NativeDownstreamAuthorizationHeaderInput* downstreamApiInput, byte* downstreamApiName)
    {
        return GetAuthorizationHeader(validationResult, downstreamApiInput, downstreamApiName);
    }

    /// <summary>
    /// Entry point for authorization header acquisition without a user context.
    /// </summary>
    /// <param name="downstreamApiInput">Borrowed per-request header acquisition overrides.</param>
    /// <param name="downstreamApiName">Borrowed zero-terminated UTF-8 service name.</param>
    /// <returns>An owned result released with <see cref="IdWebFreeDownstreamAuthorizationHeaderResult"/>.</returns>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebGetAuthorizationHeaderUnauthenticated))]
    public static NativeDownstreamAuthorizationHeaderResult* IdWebGetAuthorizationHeaderUnauthenticated(
        NativeDownstreamAuthorizationHeaderInput* downstreamApiInput, byte* downstreamApiName)
    {
        return GetAuthorizationHeader(context: null, downstreamApiInput, downstreamApiName);
    }

    /// <summary>
    /// Entry point for a downstream call with a host-supplied user context.
    /// </summary>
    /// <param name="validationResult">Borrowed host authentication context containing the subject token.</param>
    /// <param name="downstreamApiInput">Borrowed per-request HTTP input and acquisition overrides.</param>
    /// <param name="downstreamApiName">Borrowed zero-terminated UTF-8 service name.</param>
    /// <returns>An owned result released with <see cref="IdWebFreeDownstreamApiResult"/>.</returns>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebCallDownstreamApi))]
    public static NativeDownstreamApiResult* IdWebCallDownstreamApi(
        NativeValidationResult* validationResult, NativeDownstreamApiInput* downstreamApiInput, byte* downstreamApiName)
    {
        return CallDownstreamApi(validationResult, downstreamApiInput, downstreamApiName);
    }

    /// <summary>
    /// Entry point for a downstream call without a user context.
    /// </summary>
    /// <param name="downstreamApiInput">Borrowed per-request HTTP input and acquisition overrides.</param>
    /// <param name="downstreamApiName">Borrowed zero-terminated UTF-8 service name.</param>
    /// <returns>An owned result released with <see cref="IdWebFreeDownstreamApiResult"/>.</returns>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebCallDownstreamApiUnauthenticated))]
    public static NativeDownstreamApiResult* IdWebCallDownstreamApiUnauthenticated(
        NativeDownstreamApiInput* downstreamApiInput, byte* downstreamApiName)
    {
        return CallDownstreamApi(context: null, downstreamApiInput, downstreamApiName);
    }

    /// <summary>
    /// Entry point for callback-based header acquisition with a host-supplied user context.
    /// </summary>
    /// <param name="validationResult">Borrowed host authentication context containing the subject token.</param>
    /// <param name="downstreamApiInput">Borrowed per-request header acquisition overrides.</param>
    /// <param name="downstreamApiName">Borrowed zero-terminated UTF-8 service name.</param>
    /// <param name="callback">Required completion callback receiving ownership of the result; may run inline.</param>
    /// <param name="callerContext">Opaque host context passed unchanged to the callback.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebGetAuthorizationHeaderAsync))]
    public static void IdWebGetAuthorizationHeaderAsync(
        NativeValidationResult* validationResult, NativeDownstreamAuthorizationHeaderInput* downstreamApiInput, byte* downstreamApiName,
        delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void*, void> callback, void* callerContext)
    {
        SubmitGetAuthorizationHeader(validationResult, downstreamApiInput, downstreamApiName, callback, callerContext);
    }

    /// <summary>
    /// Entry point for callback-based header acquisition without a user context.
    /// </summary>
    /// <param name="downstreamApiInput">Borrowed per-request header acquisition overrides.</param>
    /// <param name="downstreamApiName">Borrowed zero-terminated UTF-8 service name.</param>
    /// <param name="callback">Required completion callback receiving ownership of the result; may run inline.</param>
    /// <param name="callerContext">Opaque host context passed unchanged to the callback.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebGetAuthorizationHeaderUnauthenticatedAsync))]
    public static void IdWebGetAuthorizationHeaderUnauthenticatedAsync(
        NativeDownstreamAuthorizationHeaderInput* downstreamApiInput, byte* downstreamApiName,
        delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void*, void> callback, void* callerContext)
    {
        SubmitGetAuthorizationHeader(context: null, downstreamApiInput, downstreamApiName, callback, callerContext);
    }

    /// <summary>
    /// Entry point for a callback-based downstream call with a host-supplied user context.
    /// </summary>
    /// <param name="validationResult">Borrowed host authentication context containing the subject token.</param>
    /// <param name="downstreamApiInput">Borrowed per-request HTTP input and acquisition overrides.</param>
    /// <param name="downstreamApiName">Borrowed zero-terminated UTF-8 service name.</param>
    /// <param name="callback">Required completion callback receiving ownership of the result; may run inline.</param>
    /// <param name="callerContext">Opaque host context passed unchanged to the callback.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebCallDownstreamApiAsync))]
    public static void IdWebCallDownstreamApiAsync(
        NativeValidationResult* validationResult, NativeDownstreamApiInput* downstreamApiInput, byte* downstreamApiName,
        delegate* unmanaged<NativeDownstreamApiResult*, void*, void> callback, void* callerContext)
    {
        SubmitCallDownstreamApi(validationResult, downstreamApiInput, downstreamApiName, callback, callerContext);
    }

    /// <summary>
    /// Entry point for a callback-based downstream call without a user context.
    /// </summary>
    /// <param name="downstreamApiInput">Borrowed per-request HTTP input and acquisition overrides.</param>
    /// <param name="downstreamApiName">Borrowed zero-terminated UTF-8 service name.</param>
    /// <param name="callback">Required completion callback receiving ownership of the result; may run inline.</param>
    /// <param name="callerContext">Opaque host context passed unchanged to the callback.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebCallDownstreamApiUnauthenticatedAsync))]
    public static void IdWebCallDownstreamApiUnauthenticatedAsync(
        NativeDownstreamApiInput* downstreamApiInput, byte* downstreamApiName,
        delegate* unmanaged<NativeDownstreamApiResult*, void*, void> callback, void* callerContext)
    {
        SubmitCallDownstreamApi(null, downstreamApiInput, downstreamApiName, callback, callerContext);
    }

    private static NativeDownstreamAuthorizationHeaderResult* GetAuthorizationHeader(
        NativeValidationResult* context, NativeDownstreamAuthorizationHeaderInput* input, byte* downstreamApiName)
    {
        IDisposable? lease = null;
        Guid correlationId = Guid.Empty;
        try
        {
            correlationId = Guid.NewGuid();
            NativeAuthorizationHeaderRequest request = NativeAuthorizationHeaderRequest.Read(context, input, downstreamApiName, out correlationId);
            lease = s_runtime.Acquire(out NativeEnvironment environment);
            return (NativeDownstreamAuthorizationHeaderResult*)Task.Run(
                () => NativeAuthorizationHeaderOperation.RunAsync(request, environment, lease, s_logging))
                .GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            s_logging.BoundaryFailure("Native header acquisition failed.");
            ReleaseLease(lease);
            try
            {
                return (NativeDownstreamAuthorizationHeaderResult*)NativeAuthorizationHeaderOperation.Failure(error, correlationId);
            }
            catch (Exception)
            {
                s_logging.BoundaryFailure("Cannot produce a native header error result.");
                return null;
            }
        }
    }

    private static void SubmitGetAuthorizationHeader(NativeValidationResult* context, NativeDownstreamAuthorizationHeaderInput* input, byte* downstreamApiName,
        delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void*, void> callback, void* callerContext)
    {
        IDisposable? lease = null;
        Guid correlationId = Guid.Empty;
        try
        {
            correlationId = Guid.NewGuid();
            if (callback is null)
            {
                throw new ArgumentException("A completion callback is required.");
            }

            NativeAuthorizationHeaderRequest request = NativeAuthorizationHeaderRequest.Read(context, input, downstreamApiName, out correlationId);
            lease = s_runtime.Acquire(out NativeEnvironment environment);
            NativeAuthorizationHeaderOperation.Submit(request, environment, lease, s_logging, (IntPtr)callback, (IntPtr)callerContext);
        }
        catch (Exception error)
        {
            s_logging.BoundaryFailure("Native header submission failed.");
            ReleaseLease(lease);
            if (callback is null)
            {
                return;
            }

            try
            {
                Complete(callback, (NativeDownstreamAuthorizationHeaderResult*)NativeAuthorizationHeaderOperation.Failure(error, correlationId), callerContext);
            }
            catch (Exception)
            {
                s_logging.BoundaryFailure("Cannot produce a native header error completion.");
            }
        }
    }

    private static NativeDownstreamApiResult* CallDownstreamApi(NativeValidationResult* context, NativeDownstreamApiInput* input, byte* name)
    {
        IDisposable? lease = null;
        Guid correlationId = Guid.Empty;
        try
        {
            correlationId = Guid.NewGuid();
            NativeDownstreamApiRequest request = NativeDownstreamApiRequest.Read(context, input, name, out correlationId);
            lease = s_runtime.Acquire(out NativeEnvironment environment);
            return (NativeDownstreamApiResult*)System.Threading.Tasks.Task.Run(
                () => NativeDownstreamApiOperation.RunAsync(request, environment, lease, s_logging)).GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            s_logging.BoundaryFailure("Native downstream call failed.");
            ReleaseLease(lease);
            try
            {
                return (NativeDownstreamApiResult*)NativeDownstreamApiOperation.Failure(error, correlationId);
            }
            catch (Exception)
            {
                s_logging.BoundaryFailure("Cannot produce a native downstream error result.");
                return null;
            }
        }
    }

    private static void SubmitCallDownstreamApi(NativeValidationResult* context, NativeDownstreamApiInput* input, byte* name,
        delegate* unmanaged<NativeDownstreamApiResult*, void*, void> callback, void* callerContext)
    {
        IDisposable? lease = null;
        Guid correlationId = Guid.Empty;
        try
        {
            correlationId = Guid.NewGuid();
            if (callback is null)
            {
                throw new ArgumentException("A completion callback is required.");
            }

            NativeDownstreamApiRequest request = NativeDownstreamApiRequest.Read(context, input, name, out correlationId);
            lease = s_runtime.Acquire(out NativeEnvironment environment);
            NativeDownstreamApiOperation.Submit(request, environment, lease, s_logging, (IntPtr)callback, (IntPtr)callerContext);
        }
        catch (Exception error)
        {
            s_logging.BoundaryFailure("Native downstream submission failed.");
            ReleaseLease(lease);
            if (callback is null)
            {
                return;
            }

            try
            {
                Complete(callback, (NativeDownstreamApiResult*)NativeDownstreamApiOperation.Failure(error, correlationId), callerContext);
            }
            catch (Exception)
            {
                s_logging.BoundaryFailure("Cannot produce a native downstream error completion.");
            }
        }
    }

    private static void ReleaseLease(IDisposable? lease)
    {
        try
        {
            lease?.Dispose();
        }
        catch (Exception)
        {
            s_logging.BoundaryFailure("Native operation lease release failed.");
        }
    }

    private static void Complete<T>(delegate* unmanaged<T*, void*, void> callback, T* result, void* callerContext)
        where T : unmanaged
    {
        try
        {
            if (callback is null)
            {
                FreeResult(result);
                s_logging.BoundaryFailure("A native completion callback is required.");
                return;
            }

            callback(result, callerContext);
        }
        catch (Exception)
        {
            s_logging.BoundaryFailure("Native error completion callback failed.");
        }
    }

    private static T* AllocateResult<T>(ReadOnlySpan<byte> errorDescription) where T : unmanaged
    {
        T* result = null;
        try
        {
            result = NativeMarshalling.AllocateResult<T>(errorDescription.Length + 1);
            errorDescription.CopyTo(new Span<byte>(result + 1, errorDescription.Length));
            return result;
        }
        catch (Exception)
        {
            FreeResult(result);
            s_logging.BoundaryFailure("Cannot allocate a native result.");
            return null;
        }
    }
}
