// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Client.Crypto;

namespace VitalStream.Client.Tests;

public sealed class HpkeVectorTests
{
    private static readonly System.Text.Json.JsonElement Rfc = Vectors.Load("rfc9180/x25519-sha256-chacha20poly1305-base.json");

    [Fact]
    public void Seal_WithTheVectorsEphemeralKey_GivesTheVectorsCiphertext()
    {
        var first = Rfc.GetProperty("encryptions")[0];

        var (enc, ciphertext) = Hpke.Seal(Rfc.Hex("pkRm"), Rfc.Hex("info"), first.Hex("pt"), first.Hex("aad"), Rfc.Hex("skEm"));

        Assert.Equal(Rfc.Hex("enc"), enc);
        Assert.Equal(first.Hex("ct"), ciphertext);
    }

    [Fact]
    public void Open_TheVectorsCiphertext_GivesThePlaintext()
    {
        var first = Rfc.GetProperty("encryptions")[0];

        var plaintext = Hpke.Open(Rfc.Hex("skRm"), Rfc.Hex("enc"), Rfc.Hex("info"), first.Hex("ct"), first.Hex("aad"));

        Assert.Equal(first.Hex("pt"), plaintext);
    }

    [Fact]
    public void Open_WithOtherInfo_Fails()
    {
        var first = Rfc.GetProperty("encryptions")[0];

        Assert.ThrowsAny<CryptographicException>(
            () => Hpke.Open(Rfc.Hex("skRm"), Rfc.Hex("enc"), [.. Rfc.Hex("info"), 0], first.Hex("ct"), first.Hex("aad")));
    }

    [Fact]
    public void Seal_ThenOpen_RoundTrips_WithAFreshEphemeralKey()
    {
        var (enc, ciphertext) = Hpke.Seal(Rfc.Hex("pkRm"), [1, 2], [3, 4, 5]);

        Assert.NotEqual(Rfc.Hex("enc"), enc);
        Assert.Equal([3, 4, 5], Hpke.Open(Rfc.Hex("skRm"), enc, [1, 2], ciphertext));
    }
}
