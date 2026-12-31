// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Identity.Web.NativeAOT;

public static unsafe partial class Entrypoint
{
    /// <summary>
    /// Validates a token against the selected inbound policies.
    /// </summary>
    /// <param name="input">Borrowed validation input.</param>
    /// <returns>An owned validation result, or null if allocation fails; release with <see cref="IdWebFreeValidationResult"/>.</returns>
    [UnmanagedCallersOnly(EntryPoint = nameof(IdWebValidate))]
    public static NativeValidationResult* IdWebValidate(NativeValidationInput* input)
    {
        return Validate(input);
    }

    /// <summary>
    /// Validates a token and delivers the result to the completion callback.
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
    /// Warms the OpenID Connect discovery and signing-key caches used for token validation.
    /// </summary>
    /// <remarks>
    /// Cancellation does not interrupt an active HTTP request. The configured request timeout
    /// bounds each metadata request independently.
    /// </remarks>
    /// <param name="timeoutInSeconds">Seconds before requesting cancellation. Zero requires a warm cache.</param>
    /// <param name="completionCallback">Required completion receiving an owned control result.</param>
    /// <param name="nativeContext">Opaque host context that must remain valid until completion.</param>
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
        if (callback is null)
        {
            s_logging.BoundaryFailure("A native completion callback is required.");
            return;
        }

        IDisposable? lease = null;
        try
        {
            lease = s_runtime.Acquire(out NativeEnvironment environment);
            Task<NativeControlErrorCode> operation = NativeValidationMetadata.PrefetchAsync(environment, lease, timeoutInSeconds);
            _ = operation.ContinueWith(completed =>
            {
                var code = completed.IsCompletedSuccessfully ? completed.Result : NativeControlErrorCode.UnexpectedPrefetchError;
                Complete(callback, AllocatePrefetchResult(code), callerContext);
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
        catch (Exception)
        {
            // PrefetchAsync owns the lease even if scheduling the continuation fails.
            Complete(callback, AllocatePrefetchResult(lease is null
                ? NativeControlErrorCode.PrefetchNotConfigured : NativeControlErrorCode.UnexpectedPrefetchError), callerContext);
        }
    }

    private static NativeControlResult* AllocatePrefetchResult(NativeControlErrorCode code) =>
        AllocateControl(code, code switch
        {
            NativeControlErrorCode.Success => default,
            NativeControlErrorCode.PrefetchNotConfigured => "Prefetch must be configured before being used."u8,
            NativeControlErrorCode.MissingMetadataManager => "No metadata manager is available."u8,
            NativeControlErrorCode.NoInboundPolicies => "No usable inbound validation policies are configured."u8,
            NativeControlErrorCode.PrefetchTimeout => "OIDC metadata prefetch timed out or was canceled."u8,
            NativeControlErrorCode.MetadataRetrievalFailed => "Policy metadata retrieval failed."u8,
            _ => "OIDC metadata prefetch failed. Check the inbound policy and metadata settings."u8,
        });
}
