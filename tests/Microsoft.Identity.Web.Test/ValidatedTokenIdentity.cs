// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Identity.Web.Test
{
    /// <summary>
    /// The identity that an authentication handler creates for the token it validated, with
    /// <see cref="CaseSensitiveClaimsIdentity.SecurityToken"/> set. Created explicitly, rather than by
    /// Microsoft.IdentityModel, so that tests don't depend on the UseClaimsIdentityType switch that other tests toggle.
    /// </summary>
    internal sealed class ValidatedTokenIdentity : CaseSensitiveClaimsIdentity
    {
        public ValidatedTokenIdentity(JsonWebToken validatedToken)
            : base(validatedToken.Claims, "AuthenticationTypes.Federation")
        {
            SecurityToken = validatedToken;
        }
    }
}
