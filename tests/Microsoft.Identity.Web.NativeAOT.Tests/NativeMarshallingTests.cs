// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using Xunit;

namespace Microsoft.Identity.Web.NativeAOT.Tests;

public unsafe sealed class NativeMarshallingTests
{
    [Fact]
    public void OwnedResultPreservesNullableUtf8Fields()
    {
        // Arrange
        string?[] values = { null, string.Empty, "\u00E9", "\uD800" };
        int payloadLength = NativeMarshalling.GetTextSize(values);
        NativeDownstreamApiResult* result = NativeMarshalling.AllocateResult<NativeDownstreamApiResult>(payloadLength);
        delegate* unmanaged<NativeDownstreamApiResult*, void> free = &Entrypoint.IdWebFreeDownstreamApiResult;
        try
        {
            Span<byte> buffer = new(result + 1, payloadLength);

            // Act
            result->CorrelationId = NativeMarshalling.WriteText(values[0], ref buffer);
            result->ErrorDescription = NativeMarshalling.WriteText(values[1], ref buffer);
            result->WWWAuthenticate = NativeMarshalling.WriteText(values[2], ref buffer);
            result->DownstreamApiResult = NativeMarshalling.WriteText(values[3], ref buffer);

            // Assert
            byte* payloadStart = (byte*)(result + 1);
            byte* payloadEnd = payloadStart + payloadLength;
            Assert.True(result->CorrelationId is null);
            Assert.True(result->ErrorDescription >= payloadStart && result->ErrorDescription < payloadEnd);
            Assert.True(result->WWWAuthenticate >= payloadStart && result->WWWAuthenticate < payloadEnd);
            Assert.True(result->DownstreamApiResult >= payloadStart && result->DownstreamApiResult < payloadEnd);
            Assert.Equal(string.Empty, NativeMarshalling.ReadText(result->ErrorDescription));
            Assert.Equal("\u00E9", NativeMarshalling.ReadText(result->WWWAuthenticate));
            Assert.Equal("\uFFFD", NativeMarshalling.ReadText(result->DownstreamApiResult));
        }
        finally
        {
            free(result);
        }
    }
}
