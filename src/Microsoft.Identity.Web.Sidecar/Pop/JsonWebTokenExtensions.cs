// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.IdentityModel.JsonWebTokens;

namespace Microsoft.Identity.Web.Sidecar.Pop;

internal static class JsonWebTokenExtensions
{
    /// <summary>Returns true when the payload contains <paramref name="claimName"/>, whatever its JSON type.</summary>
    public static bool HasClaim(this JsonWebToken token, string claimName) =>
        token.TryGetPayloadValue<object>(claimName, out _);
}
