// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Identity.Web.NativeAOT;

internal static class NativeDownstreamApiOperation
{
    internal static async Task<IntPtr> RunAsync(NativeDownstreamApiRequest request, NativeEnvironment environment, IDisposable lease, NativeLogCallbacks logging)
    {
        IntPtr ownedResult = IntPtr.Zero;
        try
        {
            using (lease)
            {
                ownedResult = await request.CallAsync(environment).ConfigureAwait(false);
            }

            return ownedResult;
        }
        catch (Exception error)
        {
            unsafe
            {
                NativeMarshalling.FreeResult((NativeDownstreamApiResult*)ownedResult);
            }

            logging.BoundaryFailure("Native downstream call failed.");
            return Failure(error, request.CorrelationId);
        }
    }

    internal static void Submit(NativeDownstreamApiRequest request, NativeEnvironment environment, IDisposable lease,
        NativeLogCallbacks logging, IntPtr callback, IntPtr context)
    {
        Task<IntPtr> operation = RunAsync(request, environment, lease, logging);
        if (operation.IsCompleted)
        {
            Complete(operation, callback, context, request.CorrelationId, logging);
            return;
        }

        _ = operation.ContinueWith(
            completed => Complete(completed, callback, context, request.CorrelationId, logging),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static void Complete(Task<IntPtr> operation, IntPtr callback, IntPtr context, Guid correlationId, NativeLogCallbacks logging)
    {
        try
        {
            IntPtr result = operation.GetAwaiter().GetResult();
            Deliver(callback, context, result);
        }
        catch (Exception error)
        {
            logging.BoundaryFailure("Native downstream completion failed.");
            try
            {
                Deliver(callback, context, Failure(error, correlationId));
            }
            catch (Exception)
            {
                logging.BoundaryFailure("Native downstream error completion failed.");
            }
        }
    }

    internal static unsafe void Deliver(IntPtr callback, IntPtr context, IntPtr result)
    {
        if (callback == IntPtr.Zero)
        {
            NativeMarshalling.FreeResult((NativeDownstreamApiResult*)result);
            throw new ArgumentException("A completion callback is required.");
        }

        ((delegate* unmanaged<NativeDownstreamApiResult*, void*, void>)callback)((NativeDownstreamApiResult*)result, (void*)context);
    }

    internal static IntPtr Failure(Exception error, Guid correlationId)
    {
        var failure = NativeAuthorizationHeaderOperation.GetFailureInfo(error);
        return Allocate(failure.Status, correlationId, error.GetType().Name + ": " + error.Message, failure.Challenge, null);
    }

    internal static unsafe IntPtr Allocate(int status, Guid correlationId, string? error, string? challenge, string? body)
    {
        NativeDownstreamApiResult* result = null;
        try
        {
            string correlationText = correlationId.ToString("D");
            int payloadLength = NativeMarshalling.GetTextSize([correlationText, error, challenge, body]);
            result = NativeMarshalling.AllocateResult<NativeDownstreamApiResult>(payloadLength);
            result->HttpResponseStatusCode = status;
            Span<byte> buffer = new(result + 1, payloadLength);
            result->CorrelationId = NativeMarshalling.WriteText(correlationText, ref buffer);
            result->ErrorDescription = NativeMarshalling.WriteText(error, ref buffer);
            result->WWWAuthenticate = NativeMarshalling.WriteText(challenge, ref buffer);
            result->DownstreamApiResult = NativeMarshalling.WriteText(body, ref buffer);
            return (IntPtr)result;
        }
        catch (Exception)
        {
            NativeMarshalling.FreeResult(result);
            throw;
        }
    }
}
