// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Identity.Abstractions;
using Microsoft.Identity.Client;

namespace Microsoft.Identity.Web.NativeAOT;

internal static class NativeAuthorizationHeaderOperation
{
    internal static async Task<IntPtr> RunAsync(NativeAuthorizationHeaderRequest request, NativeEnvironment environment, IDisposable lease, NativeLogCallbacks logging)
    {
        IntPtr ownedResult = IntPtr.Zero;
        IntPtr bindingCertificate = IntPtr.Zero;
        try
        {
            using (lease)
            {
                var outcome = await request.AcquireAsync(environment).ConfigureAwait(false);
                if (!outcome.Succeeded)
                {
                    AuthorizationHeaderError error = outcome.Error
                        ?? throw new InvalidOperationException("The SDK returned a failed header result without an error.");
                    logging.BoundaryFailure("Native header acquisition failed.");
                    ownedResult = Failure(error.Exception ?? new InvalidOperationException(error.Message),
                        request.CorrelationId, error.Metadata, error.FailureDetails);
                }
                else
                {
                    AuthorizationHeaderInformation result = outcome.Result
                        ?? throw new InvalidOperationException("The SDK returned a successful header result without header information.");
                    bindingCertificate = NativeBindingCertificate.Duplicate(result.BindingCertificate);
                    ownedResult = Allocate(200, request.CorrelationId, null, null, result.AuthorizationHeaderValue,
                        request.SessionKey, SerializeMetadata(result.Metadata), null);
                    unsafe
                    {
                        ((NativeDownstreamAuthorizationHeaderResult*)ownedResult)->BindingCertificate = bindingCertificate;
                    }
                }
            }

            return ownedResult;
        }
        catch (Exception error)
        {
            unsafe
            {
                NativeMarshalling.FreeResult((NativeDownstreamAuthorizationHeaderResult*)ownedResult);
            }

            NativeBindingCertificate.Free(bindingCertificate);
            logging.BoundaryFailure("Native header acquisition failed.");
            return Failure(error, request.CorrelationId);
        }
    }

    internal static void Submit(NativeAuthorizationHeaderRequest request, NativeEnvironment environment, IDisposable lease, NativeLogCallbacks logging, IntPtr callback, IntPtr context)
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
            logging.BoundaryFailure("Native header completion failed.");
            try
            {
                Deliver(callback, context, Failure(error, correlationId));
            }
            catch (Exception)
            {
                logging.BoundaryFailure("Native header error completion failed.");
            }
        }
    }

    internal static unsafe void Deliver(IntPtr callback, IntPtr context, IntPtr result)
    {
        if (callback == IntPtr.Zero)
        {
            try
            {
                if (result != IntPtr.Zero)
                {
                    NativeBindingCertificate.Free(((NativeDownstreamAuthorizationHeaderResult*)result)->BindingCertificate);
                }
            }
            finally
            {
                NativeMarshalling.FreeResult((NativeDownstreamAuthorizationHeaderResult*)result);
            }

            throw new ArgumentException("A completion callback is required.");
        }

        ((delegate* unmanaged<NativeDownstreamAuthorizationHeaderResult*, void*, void>)callback)(
            (NativeDownstreamAuthorizationHeaderResult*)result, (void*)context);
    }

    internal static IntPtr Failure(Exception error, Guid correlation)
        => Failure(error, correlation, null, null);

    private static IntPtr Failure(Exception error, Guid correlation, TokenAcquisitionMetadata? metadata, TokenAcquisitionFailureDetails? failureDetails)
    {
        MsalException? msal = error as MsalException
            ?? (error as MicrosoftIdentityWebChallengeUserException)?.MsalUiRequiredException;
        var failureInfo = GetFailureInfo(error);
        if (failureDetails is null && msal is not null)
        {
            var service = msal as MsalServiceException;
            failureDetails = new TokenAcquisitionFailureDetails
            {
                ErrorCode = msal.ErrorCode,
                SubError = service?.SubErrorForLogging,
                ServiceErrorCodes = service?.ErrorCodesForLogging,
                StatusCode = service is not null && service.StatusCode != 0 ? service.StatusCode : null,
                Claims = service?.Claims,
                CorrelationId = msal.CorrelationId,
            };
        }

        return Allocate(failureInfo.Status, correlation, error.GetType().Name + ": " + error.Message,
            failureInfo.Challenge, null, null, SerializeMetadata(metadata), SerializeFailureDetails(failureDetails));
    }

    private static string? SerializeMetadata(TokenAcquisitionMetadata? metadata) => metadata is null ? null
        : JsonSerializer.Serialize(metadata, NativeAuthorizationHeaderJsonContext.Default.TokenAcquisitionMetadata);

    private static string? SerializeFailureDetails(TokenAcquisitionFailureDetails? failureDetails) => failureDetails is null ? null
        : JsonSerializer.Serialize(failureDetails, NativeAuthorizationHeaderJsonContext.Default.TokenAcquisitionFailureDetails);

    internal static (int Status, string? Challenge) GetFailureInfo(Exception error)
    {
        MsalException? msal = error as MsalException
            ?? (error as MicrosoftIdentityWebChallengeUserException)?.MsalUiRequiredException;
        int status = error switch
        {
            OperationCanceledException => 504,
            ArgumentException or FormatException or JsonException or NotSupportedException => 400,
            MicrosoftIdentityWebChallengeUserException or MsalUiRequiredException => 401,
            MsalServiceException => 502,
            HttpRequestException or InvalidDataException => 502,
            _ => 500,
        };
        string? challenge = msal is MsalUiRequiredException ui && !string.IsNullOrEmpty(ui.Claims)
            ? "Bearer error=\"insufficient_claims\", claims=\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes(ui.Claims)) + "\""
            : null;
        return (status, challenge);
    }

    private static unsafe IntPtr Allocate(int status, Guid correlation, string? error, string? challenge, string? header, string? session, string? metadata, string? failure)
    {
        NativeDownstreamAuthorizationHeaderResult* result = null;
        try
        {
            string correlationText = correlation.ToString("D");
            int payloadLength = NativeMarshalling.GetTextSize([correlationText, error, challenge, header, session, metadata, failure]);
            result = NativeMarshalling.AllocateResult<NativeDownstreamAuthorizationHeaderResult>(payloadLength);
            result->HttpResponseStatusCode = status;
            Span<byte> buffer = new(result + 1, payloadLength);
            result->CorrelationId = NativeMarshalling.WriteText(correlationText, ref buffer);
            result->ErrorDescription = NativeMarshalling.WriteText(error, ref buffer);
            result->WWWAuthenticate = NativeMarshalling.WriteText(challenge, ref buffer);
            result->AuthorizationHeader = NativeMarshalling.WriteText(header, ref buffer);
            result->LongRunningWebApiSessionKey = NativeMarshalling.WriteText(session, ref buffer);
            result->Metadata = NativeMarshalling.WriteText(metadata, ref buffer);
            result->FailureDetails = NativeMarshalling.WriteText(failure, ref buffer);
            return (IntPtr)result;
        }
        catch (Exception)
        {
            NativeMarshalling.FreeResult(result);
            throw;
        }
    }
}
