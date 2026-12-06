// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using Microsoft.Extensions.Compliance.Redaction;

namespace Microsoft.Identity.Web.NativeAOT;

internal sealed class NativeLogRedactor : Redactor
{
    private const string Replacement = "[Redacted]";

    public NativeLogRedactor()
    {
    }

    public override int GetRedactedLength(ReadOnlySpan<char> input) => Replacement.Length;

    public override int Redact(ReadOnlySpan<char> source, Span<char> destination)
    {
        Replacement.AsSpan().CopyTo(destination);
        return Replacement.Length;
    }
}
