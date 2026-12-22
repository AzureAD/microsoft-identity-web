// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Microsoft.Identity.Web.NativeAOT;

public static unsafe partial class Entrypoint
{
    /// <summary>
    /// Defines the synchronous token-validation boundary.
    /// </summary>
    /// <param name="input">Borrowed validation input.</param>
    /// <returns>An owned validation result, or null if allocation fails; release with <see cref="IdWebFreeValidationResult"/>.</returns>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebValidate))]
    public static NativeValidationResult* IdWebValidate(NativeValidationInput* input)
    {
        return Validate(input);
    }

    /// <summary>
    /// Defines the callback-based token-validation boundary.
    /// </summary>
    /// <param name="input">Borrowed validation input.</param>
    /// <param name="completionCallback">Required completion receiving ownership of the validation result.</param>
    /// <param name="nativeContext">Opaque host context passed unchanged to completion.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebValidateAsync))]
    public static void IdWebValidateAsync(NativeValidationInput* input,
        delegate* unmanaged<NativeValidationResult*, void*, void> completionCallback, void* nativeContext)
    {
        SubmitValidation(input, completionCallback, nativeContext);
    }

    /// <summary>
    /// Defines metadata warm-up completion.
    /// </summary>
    /// <param name="timeoutInSeconds">Warm-up timeout in seconds.</param>
    /// <param name="completionCallback">Required completion receiving an owned control result.</param>
    /// <param name="nativeContext">Opaque host context passed unchanged to completion.</param>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebPrefetchOpenIdConfigurationAsync))]
    public static void IdWebPrefetchOpenIdConfigurationAsync(uint timeoutInSeconds,
        delegate* unmanaged<NativeControlResult*, void*, void> completionCallback, void* nativeContext)
    {
        SubmitPrefetchOpenIdConfiguration(timeoutInSeconds, completionCallback, nativeContext);
    }

    private static NativeValidationResult* Validate(NativeValidationInput* input)
    {
        IDisposable? lease = null;
        string correlationId = string.Empty;
        try
        {
            NativeValidationRequest request = NativeValidationRequest.Read(input, out correlationId);
            lease = s_runtime.Acquire(out NativeEnvironment environment);
            return (NativeValidationResult*)Task.Run(
                () => NativeValidationOperation.RunAsync(request, environment, lease, s_logging)).GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            s_logging.BoundaryFailure("Native token validation failed.");
            ReleaseLease(lease);
            try
            {
                return (NativeValidationResult*)NativeValidationOperation.Failure(error, correlationId);
            }
            catch (Exception)
            {
                s_logging.BoundaryFailure("Cannot produce a native validation error result.");
                return null;
            }
        }
    }

    private static void SubmitValidation(NativeValidationInput* input,
        delegate* unmanaged<NativeValidationResult*, void*, void> callback, void* callerContext)
    {
        IDisposable? lease = null;
        string correlationId = string.Empty;
        try
        {
            if (callback is null)
            {
                throw new ArgumentException("A completion callback is required.");
            }

            NativeValidationRequest request = NativeValidationRequest.Read(input, out correlationId);
            lease = s_runtime.Acquire(out NativeEnvironment environment);
            NativeValidationOperation.Submit(request, environment, lease, s_logging, (IntPtr)callback, (IntPtr)callerContext);
        }
        catch (Exception error)
        {
            s_logging.BoundaryFailure("Native validation submission failed.");
            ReleaseLease(lease);
            if (callback is null)
            {
                return;
            }

            try
            {
                Complete(callback, (NativeValidationResult*)NativeValidationOperation.Failure(error, correlationId), callerContext);
            }
            catch (Exception)
            {
                s_logging.BoundaryFailure("Cannot produce a native validation error completion.");
            }
        }
    }

    private static void SubmitPrefetchOpenIdConfiguration(uint timeoutInSeconds,
        delegate* unmanaged<NativeControlResult*, void*, void> callback, void* callerContext)
    {
        try
        {
            if (callback is null)
            {
                throw new ArgumentException("A completion callback is required.");
            }

            Complete(callback,
                AllocateControl(NativeControlErrorCode.ConfigurationError, "Token-validation metadata prefetch is not implemented."u8),
                callerContext);
        }
        catch (Exception)
        {
            s_logging.BoundaryFailure("Native metadata submission failed.");
            if (callback is null)
            {
                return;
            }

            try
            {
                Complete(callback,
                    AllocateControl(NativeControlErrorCode.ConfigurationError, "Native metadata prefetch failed."u8),
                    callerContext);
            }
            catch (Exception)
            {
                s_logging.BoundaryFailure("Cannot produce a native metadata error completion.");
            }
        }
    }
}
