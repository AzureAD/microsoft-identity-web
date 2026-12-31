// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Identity.Web.NativeAOT.Policy;
using Microsoft.Identity.Web.Policy;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Identity.Web.NativeAOT;

internal static class NativeValidationOperation
{
    internal static async Task<IntPtr> RunAsync(
        NativeValidationRequest request, NativeEnvironment environment, IDisposable lease, NativeLogCallbacks logging)
    {
        IntPtr ownedResult = IntPtr.Zero;
        try
        {
            using (lease)
            {
                InboundValidationResult outcome = await ValidateAsync(request, environment).ConfigureAwait(false);
                var errors = Flatten(outcome.Errors);
                string? description = outcome.ErrorDescription;
                if (outcome.StatusCode == 401 && errors.Length != 0)
                {
                    description = string.Join(" ", errors.Select(error => error switch
                    {
                        SecurityTokenInvalidAudienceException => "Audience validation failed.",
                        AuthenticationFailureException => error.Message,
                        _ => outcome.ErrorDescription,
                    }));
                }

                ownedResult = Allocate(outcome.StatusCode, request.CorrelationId, description,
                    outcome.Challenge, outcome.SubjectToken, outcome.Claims, errors);
            }

            return ownedResult;
        }
        catch (Exception error)
        {
            unsafe
            {
                NativeMarshalling.FreeResult((NativeValidationResult*)ownedResult);
            }

            logging.BoundaryFailure("Native token validation failed.");
            return Failure(error, request.CorrelationId);
        }
    }

    private static async Task<InboundValidationResult> ValidateAsync(NativeValidationRequest request, NativeEnvironment environment)
    {
        var policies = environment.ValidationPolicies;
        if (environment.ValidationConfigurationError is { } error)
        {
            throw new InvalidOperationException(error);
        }

        var invalid = InboundPolicyOverride.SelectPolicies(policies, request.PolicyOverrides, out var selected, out var replacements);
        if (invalid is not null)
        {
            return new InboundValidationResult(401, invalid.Message, JwtBearerDefaults.AuthenticationScheme, null, [], [invalid]);
        }

        var previous = InboundTokenRestrictions.Overrides.Value;
        try
        {
            InboundTokenRestrictions.Overrides.Value = replacements;
            return await InboundTokenValidator.ValidateAsync(
                environment.Services, selected, request.Headers, request.OriginalUri, request.OriginalMethod, request.CorrelationId,
                InboundTokenRestrictions.CheckToken).ConfigureAwait(false);
        }
        finally
        {
            InboundTokenRestrictions.Overrides.Value = previous;
        }
    }

    internal static void Submit(
        NativeValidationRequest request, NativeEnvironment environment, IDisposable lease,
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
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static void Complete(
        Task<IntPtr> operation, IntPtr callback, IntPtr context, string correlationId, NativeLogCallbacks logging)
    {
        try
        {
            IntPtr result = operation.GetAwaiter().GetResult();
            Deliver(callback, context, result);
        }
        catch (Exception error)
        {
            logging.BoundaryFailure("Native validation completion failed.");
            try
            {
                Deliver(callback, context, Failure(error, correlationId));
            }
            catch (Exception)
            {
                logging.BoundaryFailure("Native validation error completion failed.");
            }
        }
    }

    internal static unsafe void Deliver(IntPtr callback, IntPtr context, IntPtr result)
    {
        if (callback == IntPtr.Zero)
        {
            NativeMarshalling.FreeResult((NativeValidationResult*)result);
            throw new ArgumentException("A completion callback is required.");
        }

        ((delegate* unmanaged<NativeValidationResult*, void*, void>)callback)((NativeValidationResult*)result, (void*)context);
    }

    internal static IntPtr Failure(Exception error, string correlationId)
    {
        var failure = NativeAuthorizationHeaderOperation.GetFailureInfo(error);
        return Allocate(failure.Status, correlationId, "Native token validation failed.", failure.Challenge, null, [], Flatten([error]));
    }

    private static Exception[] Flatten(IEnumerable<Exception> errors) =>
        errors.SelectMany(error => error is AggregateException aggregate
            ? aggregate.Flatten().InnerExceptions.AsEnumerable() : [error]).ToArray();

    private static NativeErrorCode GetErrorCode(Exception error) => error switch
    {
        SecurityTokenNotYetValidException => NativeErrorCode.TokenNotYetValid,
        SecurityTokenExpiredException => NativeErrorCode.TokenExpired,
        SecurityTokenNoExpirationException => NativeErrorCode.MissingExpirationTime,
        SecurityTokenInvalidLifetimeException lifetime when lifetime.NotBefore > lifetime.Expires => NativeErrorCode.NotBeforeAfterExpires,
        SecurityTokenInvalidAudienceException => NativeErrorCode.InvalidAudience,
        SecurityTokenInvalidIssuerException => NativeErrorCode.InvalidIssuer,
        SecurityTokenSignatureKeyNotFoundException => NativeErrorCode.MissingSigningToken,
        SecurityTokenInvalidSignatureException or SecurityTokenInvalidSigningKeyException => NativeErrorCode.InvalidSignature,
        SecurityTokenMalformedException => NativeErrorCode.InvalidTokenFormat,
        _ => NativeErrorCode.Other,
    };

    private static unsafe IntPtr Allocate(
        int status, string correlation, string? error, string? challenge, string? token,
        IReadOnlyList<Claim> claims, IReadOnlyList<Exception> errors)
    {
        NativeValidationResult* result = null;
        try
        {
            int textLength = NativeMarshalling.GetTextSize([correlation, error, challenge, token,
                token is null ? null : "Access", token is null ? null : "Bearer"]);
            foreach (Claim claim in claims)
            {
                textLength = checked(textLength + NativeMarshalling.GetTextSize([claim.Type, claim.Value]));
            }

            foreach (Exception failure in errors)
            {
                textLength = checked(textLength + NativeMarshalling.GetTextSize([failure.GetType().Name, failure.Message]));
            }

            int arrayLength = checked(claims.Count * sizeof(NativeClaim) + errors.Count * sizeof(NativeErrorEntry));
            result = NativeMarshalling.AllocateResult<NativeValidationResult>(checked(arrayLength + textLength));
            byte* arrays = (byte*)(result + 1);
            result->SubjectClaims = claims.Count == 0 ? null : (NativeClaim*)arrays;
            result->SubjectClaimsCount = checked((uint)claims.Count);
            arrays += claims.Count * sizeof(NativeClaim);
            result->Errors = errors.Count == 0 ? null : (NativeErrorEntry*)arrays;
            result->ErrorCount = checked((uint)errors.Count);
            Span<byte> text = new(arrays + errors.Count * sizeof(NativeErrorEntry), textLength);
            result->HttpResponseStatusCode = status;
            result->CorrelationId = NativeMarshalling.WriteText(correlation, ref text);
            result->ErrorDescription = NativeMarshalling.WriteText(error, ref text);
            result->WWWAuthenticate = NativeMarshalling.WriteText(challenge, ref text);
            result->SubjectToken = NativeMarshalling.WriteText(token, ref text);
            result->SubjectTokenType = NativeMarshalling.WriteText(token is null ? null : "Access", ref text);
            result->AuthenticationScheme = NativeMarshalling.WriteText(token is null ? null : "Bearer", ref text);
            for (int i = 0; i < claims.Count; i++)
            {
                result->SubjectClaims[i].Name = NativeMarshalling.WriteText(claims[i].Type, ref text);
                result->SubjectClaims[i].Value = NativeMarshalling.WriteText(claims[i].Value, ref text);
            }

            for (int i = 0; i < errors.Count; i++)
            {
                result->Errors[i].ErrorType = NativeMarshalling.WriteText(errors[i].GetType().Name, ref text);
                result->Errors[i].ErrorCode = (int)GetErrorCode(errors[i]);
                result->Errors[i].ErrorMessage = NativeMarshalling.WriteText(errors[i].Message, ref text);
            }

            return (IntPtr)result;
        }
        catch (Exception)
        {
            NativeMarshalling.FreeResult(result);
            throw;
        }
    }
}
