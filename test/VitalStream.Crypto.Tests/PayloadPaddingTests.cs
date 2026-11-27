// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Payload;

namespace VitalStream.Crypto.Tests;

public sealed class PayloadPaddingTests
{
    [Theory]
    [InlineData("")]
    [InlineData("80")]
    [InlineData("00")]
    public void PayloadsEndingInMarkerOrZero_RoundTrip(string payloadHex)
    {
        var payload = Convert.FromHexString(payloadHex);
        var padded = new byte[PayloadPadding.PaddedLength(payload.Length)];

        PayloadPadding.Pad(payload, padded);

        Assert.Equal(payload.Length, PayloadPadding.UnpaddedLength(padded));
    }

    [Theory]
    [InlineData(64, -1, 0)]
    [InlineData(64, 10, 1)]
    [InlineData(128, 10, 0)]
    [InlineData(65, 64, 0)]
    [InlineData(0, -1, 0)]
    public void MissingMisplacedOrUnbucketedMarker_IsRejected(int length, int markerAt, int trailingByte)
    {
        var padded = new byte[length];
        if (markerAt >= 0)
        {
            padded[markerAt] = 0x80;
        }

        if (length > 0)
        {
            padded[^1] |= (byte)trailingByte;
        }

        Assert.Throws<CryptographicException>(() => PayloadPadding.UnpaddedLength(padded));
    }
}
