// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Payload;

namespace VitalStream.Crypto.Tests;

public sealed class DataKeySealerTests : IDisposable
{
    private static readonly DataKeyContext Context = new(Guid.Parse("00000000-0000-4000-8000-000000000001"), "vitals", 1);

    private static readonly SampleAad Aad = new(Context.UserId, Guid.NewGuid(), "HKQuantityTypeIdentifierHeartRate", 0, 1, Guid.NewGuid(), 1);

    private readonly Key groupKey = Key.Create(KeyAgreementAlgorithm.X25519);

    public void Dispose() => groupKey.Dispose();

    [Fact]
    public void Open_ReturnsTheSameDataKey()
    {
        var (dataKey, sealedKey) = DataKeySealer.Create(groupKey.PublicKey, Context);
        using var created = dataKey;
        var sealedBox = SamplePayloadCipher.Seal(created, Aad, "synthetic"u8);

        using var opened = DataKeySealer.Open(groupKey, Context, sealedKey);

        Assert.Equal("synthetic"u8.ToArray(), SamplePayloadCipher.Open(opened, Aad, sealedBox));
    }

    [Fact]
    public void OpenedDataKey_CarriesTheStoredCommitTag()
    {
        var (dataKey, sealedKey) = DataKeySealer.Create(groupKey.PublicKey, Context);
        using var created = dataKey;

        using var opened = DataKeySealer.Open(groupKey, Context, sealedKey);

        Assert.Equal(sealedKey.CommitTag, created.CommitTag.ToArray());
        Assert.Equal(sealedKey.CommitTag, opened.CommitTag.ToArray());
    }

    [Fact]
    public void Open_FailsUnderAnotherUserGroupEpochOrGroupKey()
    {
        var (dataKey, sealedKey) = DataKeySealer.Create(groupKey.PublicKey, Context);
        dataKey.Dispose();
        using var otherGroupKey = Key.Create(KeyAgreementAlgorithm.X25519);

        AssertOpenFails(groupKey, Context with { UserId = Guid.Parse("00000000-0000-4000-8000-000000000002") }, sealedKey);
        AssertOpenFails(groupKey, Context with { Group = "sleep" }, sealedKey);
        Assert.Throws<ArgumentException>(() => DataKeySealer.Open(groupKey, Context with { Group = "synthetic" }, sealedKey));
        AssertOpenFails(groupKey, Context with { GroupEpoch = 2 }, sealedKey);
        AssertOpenFails(otherGroupKey, Context, sealedKey);
    }

    [Fact]
    public void Open_FailsWhenTheCommitmentTagDoesNotMatch()
    {
        var (dataKey, sealedKey) = DataKeySealer.Create(groupKey.PublicKey, Context);
        dataKey.Dispose();
        var otherKeyTag = KeyCommitment.Compute(new byte[DataKeySealer.DataKeySize]);
        var flipped = (byte[])sealedKey.CommitTag.Clone();
        flipped[0] ^= 0x01;

        AssertOpenFails(groupKey, Context, sealedKey with { CommitTag = otherKeyTag });
        AssertOpenFails(groupKey, Context, sealedKey with { CommitTag = flipped });
        AssertOpenFails(groupKey, Context, sealedKey with { CommitTag = sealedKey.CommitTag[..16] });
        AssertOpenFails(groupKey, Context, sealedKey with { WrappedKey = sealedKey.WrappedKey[..^1] });
    }

    [Fact]
    public void Create_RefusesAnUnknownGroup()
    {
        Assert.Throws<ArgumentException>(() => DataKeySealer.Create(groupKey.PublicKey, Context with { Group = "synthetic" }));
    }

    [Fact]
    public void Open_NullInputsThrowArgumentNullException()
    {
        var (dataKey, sealedKey) = DataKeySealer.Create(groupKey.PublicKey, Context);
        dataKey.Dispose();

        Assert.Throws<ArgumentNullException>(() => DataKeySealer.Open(null!, Context, sealedKey));
        Assert.Throws<ArgumentNullException>(() => DataKeySealer.Open(groupKey, null!, sealedKey));
        Assert.Throws<ArgumentNullException>(() => DataKeySealer.Open(groupKey, Context, null!));
        Assert.Throws<ArgumentNullException>(() => DataKeySealer.Open(groupKey, Context, sealedKey with { EncapsulatedKey = null! }));
        Assert.Throws<ArgumentNullException>(() => DataKeySealer.Open(groupKey, Context, sealedKey with { WrappedKey = null! }));
        Assert.Throws<ArgumentNullException>(() => DataKeySealer.Open(groupKey, Context, sealedKey with { CommitTag = null! }));
        Assert.Equal(nameof(SealedDataKey), sealedKey.ToString());
    }

    [Fact]
    public void Commitment_DiffersPerKeyAndVerifiesOnlyItsOwnKey()
    {
        var keyA = new byte[DataKeySealer.DataKeySize];
        var keyB = new byte[DataKeySealer.DataKeySize];
        keyB[0] = 1;

        Assert.NotEqual(KeyCommitment.Compute(keyA), KeyCommitment.Compute(keyB));
        Assert.True(KeyCommitment.Verify(keyA, KeyCommitment.Compute(keyA)));
        Assert.False(KeyCommitment.Verify(keyA, KeyCommitment.Compute(keyB)));
    }

    private static void AssertOpenFails(Key key, DataKeyContext context, SealedDataKey sealedKey) =>
        Assert.Throws<CryptographicException>(() => DataKeySealer.Open(key, context, sealedKey));
}
