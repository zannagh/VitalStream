// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Payload;

namespace VitalStream.Crypto.Tests;

public sealed class SamplePayloadCipherTests : IDisposable
{
    private static readonly DataKeyContext Context = new(Guid.Parse("00000000-0000-4000-8000-000000000001"), "vitals", 1);

    private static readonly SampleAad Aad = new(
        Context.UserId,
        Guid.Parse("00000000-0000-4000-8000-0000000000a1"),
        "HKQuantityTypeIdentifierHeartRate",
        1_767_225_600_000_000,
        1_767_225_660_000_000,
        Guid.Parse("00000000-0000-4000-8000-0000000000b1"),
        1);

    private static readonly byte[] Payload = "{\"v\":1,\"synthetic\":true}"u8.ToArray();

    private readonly DataKey dataKey = NewDataKey(Context);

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
            Aad with { Type = "HKQuantityTypeIdentifierRestingHeartRate" },
            Aad with { StartUs = Aad.StartUs + 1 },
            Aad with { EndUs = Aad.EndUs + 1 },
            Aad with { SourceId = Guid.Parse("00000000-0000-4000-8000-0000000000b2") },
            Aad with { PayloadVersion = 2 },
        ];

        foreach (var aad in moved)
        {
            Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, aad, sealedBox));
        }
    }

    [Fact]
    public void Open_FailsForAnotherKeyOrAlteredOrMisSizedInput()
    {
        var sealedBox = SamplePayloadCipher.Seal(dataKey, Aad, Payload);
        using var otherKey = NewDataKey(Context);
        var altered = (byte[])sealedBox.Clone();
        altered[^1] ^= 0x01;

        Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(otherKey, Aad, sealedBox));
        Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, Aad, altered));
        Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, Aad, sealedBox[..^1]));
        Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, Aad, [.. sealedBox, 0]));
        Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, Aad, []));
    }

    [Fact]
    public void TypesOutsideTheDataKeysGroup_AreRefusedBothWays()
    {
        var sealedBox = SamplePayloadCipher.Seal(dataKey, Aad, Payload);
        SampleAad[] foreign =
        [
            Aad with { Type = "HKCategoryTypeIdentifierSleepAnalysis" },
            Aad with { Type = "SyntheticUnknownType" },
            Aad with { UserId = Guid.Parse("00000000-0000-4000-8000-000000000002") },
        ];

        foreach (var aad in foreign)
        {
            Assert.Throws<ArgumentException>(() => SamplePayloadCipher.Seal(dataKey, aad, Payload));
            Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, aad, sealedBox));
        }
    }

    [Fact]
    public void Seal_StopsAtTheSealLimit()
    {
        using var key = NewDataKey(Context);
        for (long i = 0; i < DataKey.MaxSeals; i++)
        {
            key.CountSeal();
        }

        Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Seal(key, Aad, Payload));
    }

    [Fact]
    public void NullInputs_ThrowArgumentNullException()
    {
        var sealedBox = SamplePayloadCipher.Seal(dataKey, Aad, Payload);

        Assert.Throws<ArgumentNullException>(() => SamplePayloadCipher.Seal(null!, Aad, Payload));
        Assert.Throws<ArgumentNullException>(() => SamplePayloadCipher.Seal(dataKey, null!, Payload));
        Assert.Throws<ArgumentNullException>(() => SamplePayloadCipher.Open(dataKey, Aad with { Type = null! }, sealedBox));
    }

    [Fact]
    public void ToString_PrintsNoMetadata()
    {
        Assert.Equal(nameof(SampleAad), Aad.ToString());
        Assert.Equal(nameof(DataKeyContext), Context.ToString());
        Assert.Equal(nameof(DataKey), dataKey.ToString());
    }

    internal static DataKey NewDataKey(DataKeyContext context) =>
        DataKey.FromBytes(RandomNumberGenerator.GetBytes(DataKeySealer.DataKeySize), context);
}
