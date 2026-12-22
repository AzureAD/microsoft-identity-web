// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

#if NET10_0_OR_GREATER

using System;
using System.Collections.Generic;
using System.Security.Claims;

namespace Microsoft.Identity.Web.Policy;

internal sealed class InboundValidationResult(
    int statusCode, string? errorDescription, string? challenge, string? subjectToken,
    IReadOnlyList<Claim> claims, IReadOnlyList<Exception> errors)
{
    internal int StatusCode { get; } = statusCode;
    internal string? ErrorDescription { get; } = errorDescription;
    internal string? Challenge { get; } = challenge;
    internal string? SubjectToken { get; } = subjectToken;
    internal IReadOnlyList<Claim> Claims { get; } = claims;
    internal IReadOnlyList<Exception> Errors { get; } = errors;
}

#endif
