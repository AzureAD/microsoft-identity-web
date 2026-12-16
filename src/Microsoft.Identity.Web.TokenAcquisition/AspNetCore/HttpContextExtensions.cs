// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Identity.Web
{
    /*
     * Used by Microsoft.Identity.Web, Microsoft.Identity.Web.SideCar
     * Any changes to this member (including removal) can cause runtime failures.
     * Treat as a public member.
     */
    internal static class HttpContextExtensions
    {
        private const string BearerPrefix = Constants.Bearer + " ";

        /// <summary>
        /// Keep the validated token associated with the HTTP request.
        /// </summary>
        /// <param name="httpContext">HTTP context.</param>
        /// <param name="token">Token to preserve after the token is validated so that
        /// it can be used in the actions.</param>
        /*
         * Used by Microsoft.Identity.Web
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal static void StoreTokenUsedToCallWebAPI(this HttpContext httpContext, SecurityToken? token)
        {
            // lock due to https://learn.microsoft.com/aspnet/core/performance/performance-best-practices?#do-not-access-httpcontext-from-multiple-threads
            lock (httpContext)
            {
                httpContext.Items[Constants.JwtSecurityTokenUsedToCallWebApi] = token;
            }
        }

        /// <summary>
        /// Get the parsed information about the token used to call the web API.
        /// </summary>
        /// <param name="httpContext">HTTP context associated with the current request.</param>
        /// <returns><see cref="SecurityToken"/> used to call the web API.</returns>
        /*
         * Used by Microsoft.Identity.Web.SideCar
         * Any changes to this member (including removal) can cause runtime failures.
         * Treat as a public member.
         */
        internal static SecurityToken? GetTokenUsedToCallWebAPI(this HttpContext httpContext)
        {
            // lock due to https://learn.microsoft.com/aspnet/core/performance/performance-best-practices?#do-not-access-httpcontext-from-multiple-threads
            lock (httpContext)
            {
                return httpContext.Items[Constants.JwtSecurityTokenUsedToCallWebApi] as SecurityToken;
            }
        }

        /// <summary>
        /// Get the bearer token presented in the <c>Authorization</c> header of the request, when an
        /// authentication handler validated it and attached it to one of the identities of the user.
        /// </summary>
        /// <param name="httpContext">HTTP context associated with the current request.</param>
        /// <returns>The validated <see cref="SecurityToken"/>, or <c>null</c> if no identity of the user
        /// carries the bearer token of the request.</returns>
        /// <remarks>
        /// Authentication handlers other than the Microsoft.Identity.Web JWT bearer integration don't call
        /// <see cref="StoreTokenUsedToCallWebAPI(HttpContext, SecurityToken?)"/>, but Microsoft.IdentityModel
        /// sets <see cref="CaseSensitiveClaimsIdentity.SecurityToken"/> on the identity it creates for the token
        /// it validated. Only the bearer token of the request is returned, so that a validated token which isn't
        /// the caller's access token, such as an ID token validated by the OpenID Connect handler, is never
        /// used as an on-behalf-of assertion.
        /// </remarks>
        internal static SecurityToken? GetValidatedBearerToken(this HttpContext httpContext)
        {
            // lock due to https://learn.microsoft.com/aspnet/core/performance/performance-best-practices?#do-not-access-httpcontext-from-multiple-threads
            lock (httpContext)
            {
                string authorization = httpContext.Request.Headers.Authorization.ToString();
                if (!authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                string bearerToken = authorization.Substring(BearerPrefix.Length).Trim();
                foreach (ClaimsIdentity identity in httpContext.User.Identities)
                {
                    if (identity is CaseSensitiveClaimsIdentity { SecurityToken: { } token }
                        && string.Equals(GetEncodedToken(token), bearerToken, StringComparison.Ordinal))
                    {
                        return token;
                    }
                }

                return null;
            }
        }

        private static string? GetEncodedToken(SecurityToken token)
        {
            return token switch
            {
                JsonWebToken jsonWebToken => jsonWebToken.EncodedToken,
                JwtSecurityToken jwtSecurityToken => jwtSecurityToken.RawData,
                _ => null,
            };
        }
    }
}
