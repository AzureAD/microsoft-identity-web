// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Security.Claims;
using Microsoft.Identity.Abstractions;

namespace Microsoft.Identity.Web.NativeAOT;

internal readonly struct NativeAcquisitionContext
{
    internal NativeAcquisitionContext(DownstreamApiOptions downstreamOptions, TokenAcquisitionOptions tokenOptions, ClaimsPrincipal? user)
    {
        DownstreamOptions = downstreamOptions;
        TokenOptions = tokenOptions;
        User = user;
    }

    internal DownstreamApiOptions DownstreamOptions { get; }
    internal TokenAcquisitionOptions TokenOptions { get; }
    internal ClaimsPrincipal? User { get; }
}
