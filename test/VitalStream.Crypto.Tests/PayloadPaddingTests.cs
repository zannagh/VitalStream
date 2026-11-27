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
    [InlineData("0000")]
    [InlineData("8001")]
    [InlineData("")]
    public void MissingOrMisplacedMarker_IsRejected(string paddedHex)
    {
        Assert.Throws<CryptographicException>(() => PayloadPadding.UnpaddedLength(Convert.FromHexString(paddedHex)));
    }
}
