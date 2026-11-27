// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Payload;

namespace VitalStream.Crypto.Tests;

public sealed class SamplePayloadCipherTests : IDisposable
{
    private static readonly SampleAad Aad = new(
        Guid.Parse("00000000-0000-4000-8000-000000000001"),
        Guid.Parse("00000000-0000-4000-8000-0000000000a1"),
        "synthetic.type",
        1_767_225_600_000_000,
        1_767_225_660_000_000,
        "synthetic-source",
        1);

    private static readonly byte[] Payload = "{\"v\":1,\"synthetic\":true}"u8.ToArray();

    private readonly Key dataKey = Key.Create(AeadAlgorithm.ChaCha20Poly1305);

    public void Dispose() => dataKey.Dispose();

    [Fact]
    public void SealThenOpen_ReturnsPayload()
    {
        var sealedBox = SamplePayloadCipher.Seal(dataKey, Aad, Payload);

        Assert.Equal(Payload, SamplePayloadCipher.Open(dataKey, Aad, sealedBox));
    }

    [Theory]
    [InlineData(0, 64)]
    [InlineData(63, 64)]
    [InlineData(64, 128)]
    [InlineData(200, 256)]
    public void SealedLength_HidesPayloadLengthWithin64ByteBuckets(int payloadLength, int paddedLength)
    {
        var payload = new byte[payloadLength];

        var sealedBox = SamplePayloadCipher.Seal(dataKey, Aad, payload);

        Assert.Equal(SamplePayloadCipher.NonceSize + paddedLength + SamplePayloadCipher.TagSize, sealedBox.Length);
        Assert.Equal(payload, SamplePayloadCipher.Open(dataKey, Aad, sealedBox));
    }

    [Fact]
    public void Seal_DrawsAFreshNonceEachTime()
    {
        var first = SamplePayloadCipher.Seal(dataKey, Aad, Payload);
        var second = SamplePayloadCipher.Seal(dataKey, Aad, Payload);

        Assert.NotEqual(first[..SamplePayloadCipher.NonceSize], second[..SamplePayloadCipher.NonceSize]);
    }

    [Fact]
    public void Open_FailsWhenAnyBoundColumnDiffers()
    {
        var sealedBox = SamplePayloadCipher.Seal(dataKey, Aad, Payload);
        SampleAad[] moved =
        [
            Aad with { UserId = Guid.Parse("00000000-0000-4000-8000-000000000002") },
            Aad with { SampleUuid = Guid.Parse("00000000-0000-4000-8000-0000000000a2") },
            Aad with { Type = "synthetic.other" },
            Aad with { StartUs = Aad.StartUs + 1 },
            Aad with { EndUs = Aad.EndUs + 1 },
            Aad with { SourceId = "synthetic-source-2" },
            Aad with { PayloadVersion = 2 },
        ];

        foreach (var aad in moved)
        {
            Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, aad, sealedBox));
        }
    }

    [Fact]
    public void Open_FailsForAnotherKeyOrAlteredOrShortInput()
    {
        var sealedBox = SamplePayloadCipher.Seal(dataKey, Aad, Payload);
        using var otherKey = Key.Create(AeadAlgorithm.ChaCha20Poly1305);
        var altered = (byte[])sealedBox.Clone();
        altered[^1] ^= 0x01;

        Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(otherKey, Aad, sealedBox));
        Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, Aad, altered));
        Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, Aad, sealedBox[..^1]));
        Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, Aad, []));
    }

    [Fact]
    public void Seal_RejectsAKeyOfAnotherAlgorithm()
    {
        using var wrapKey = Key.Create(AeadAlgorithm.XChaCha20Poly1305);

        Assert.Throws<ArgumentException>(() => SamplePayloadCipher.Seal(wrapKey, Aad, Payload));
    }
}
