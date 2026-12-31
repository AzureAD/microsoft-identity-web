// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#if NET10_0_OR_GREATER

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.IdentityModel.Tokens.Jwt;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Identity.Web.Policy;

internal static class InboundTokenValidator
{
    internal static Task<InboundValidationResult> ValidateAsync(
        IServiceProvider services, IReadOnlyList<InboundValidationPolicy> policies,
        IReadOnlyDictionary<string, StringValues> headers, string? originalUri, string? originalMethod, string correlationId)
    {
        return ValidateAsync(services, policies, headers, originalUri, originalMethod, correlationId, validateToken: null);
    }

    internal static async Task<InboundValidationResult> ValidateAsync(
        IServiceProvider services, IReadOnlyList<InboundValidationPolicy> policies,
        IReadOnlyDictionary<string, StringValues> headers, string? originalUri, string? originalMethod, string correlationId,
        Func<InboundValidationPolicy, SecurityToken, Exception?>? validateToken)
    {
        if (policies.Count == 0)
        {
            throw new InvalidOperationException("Inbound validation is not configured.");
        }

        if (validateToken is null && policies.Any(policy => policy.ValidTenantIds.Count != 0 || policy.ValidApplicationIds.Count != 0
            || !policy.AllowAppTokens || !policy.AllowUserTokens))
        {
            throw new NotSupportedException("Tenant/application allowlists and token-type restrictions are not supported by this validation path.");
        }

        using IServiceScope scope = services.CreateScope();
        var context = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            TraceIdentifier = correlationId,
        };
        if (!string.IsNullOrEmpty(originalMethod))
        {
            context.Request.Method = originalMethod;
        }

        if (!string.IsNullOrEmpty(originalUri))
        {
            if (!Uri.TryCreate(originalUri, UriKind.Absolute, out Uri? uri))
            {
                throw new ArgumentException("The original URI must be absolute.");
            }

            context.Request.Scheme = uri.Scheme;
            context.Request.Host = uri.Port < 0 ? new HostString(uri.Host) : HostString.FromUriComponent(uri);
            if (uri.AbsolutePath.StartsWith("/", StringComparison.Ordinal))
            {
                context.Request.Path = PathString.FromUriComponent(uri);
            }

            context.Request.QueryString = QueryString.FromUriComponent(uri);
        }

        IDictionary<string, StringValues> requestHeaders = context.Request.Headers;
        foreach (var header in headers)
        {
            requestHeaders.Add(header.Key, header.Value);
        }

        var failures = new List<Exception>();
        string? challenge = null;
        foreach (InboundValidationPolicy policy in policies)
        {
            AuthenticateResult authentication = await context.AuthenticateAsync(policy.Scheme).ConfigureAwait(false);
            if (authentication.Succeeded)
            {
                SecurityToken? validated = context.GetTokenUsedToCallWebAPI();
                string? token = validated switch
                {
                    JsonWebToken jwt => jwt.EncodedToken,
                    JwtSecurityToken jwt => jwt.RawData,
                    _ => null,
                };
                if (validated is null || string.IsNullOrEmpty(token) || authentication.Principal is null)
                {
                    throw new InvalidOperationException("Authentication succeeded without a validated subject token and principal.");
                }

                if (validateToken?.Invoke(policy, validated) is not { } rejection)
                {
                    return new InboundValidationResult(200, null, null, token,
                        authentication.Principal.Claims.ToArray(), []);
                }

                failures.Add(rejection);
            }
            else if (authentication.Failure is Exception failure)
            {
                if (!IsAuthenticationFailure(failure))
                {
                    ExceptionDispatchInfo.Capture(failure).Throw();
                }

                failures.Add(failure);
            }

            context.Response.Headers.Clear();
            await context.ChallengeAsync(policy.Scheme).ConfigureAwait(false);
            challenge ??= context.Response.Headers.WWWAuthenticate.ToString();
        }

        if (failures.Count == 0)
        {
            failures.Add(new AuthenticationFailureException("A Bearer Authorization header is required."));
        }

        return new InboundValidationResult(401, "Bearer authentication failed.",
            string.IsNullOrEmpty(challenge) ? JwtBearerDefaults.AuthenticationScheme : challenge, null, [], failures);
    }

    private static bool IsAuthenticationFailure(Exception error) =>
        error is SecurityTokenException or SecurityTokenMalformedException or AuthenticationFailureException
        || (error is AggregateException aggregate && aggregate.InnerExceptions.Count != 0
            && aggregate.InnerExceptions.All(IsAuthenticationFailure));
}

#endif
