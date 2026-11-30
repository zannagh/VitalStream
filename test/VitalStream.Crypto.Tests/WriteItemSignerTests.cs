// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Writes;

namespace VitalStream.Crypto.Tests;

public sealed class WriteItemSignerTests
{
    private static readonly JsonElement Vector = VectorFile.Load("vs1/write-item.json");

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Vector_MessageAndSignatureMatch(int index)
    {
        var data = Vector.GetProperty("cases")[index];
        using var qsk = SigningKeys.FromSeed(Vector.Hex("qsk_seed"));
        var item = ItemOf(data);

        Assert.Equal(Vector.Hex("qsk_public"), SigningKeys.PublicKeyBytes(qsk));
        Assert.Equal(data.Hex("payload_hash"), WriteItemSigner.PayloadHash(Vector.Hex("hpke_enc"), Vector.Hex("ciphertext")));
        Assert.Equal(data.Hex("message"), WriteItemSigner.Message(item));
        Assert.Equal(data.Hex("signature"), WriteItemSigner.Sign(qsk, item));
        Assert.True(WriteItemSigner.Verify(Vector.Hex("qsk_public"), item, data.Hex("signature")));
    }

    [Fact]
    public void Verify_FailsForAnyChangedField()
    {
        using var qsk = SigningKeys.Create();
        var publicKey = SigningKeys.PublicKeyBytes(qsk);
        var item = ItemOf(Vector.GetProperty("cases")[0]);
        var signature = WriteItemSigner.Sign(qsk, item);
        WriteItem[] changed =
        [
            item with { WriteId = Guid.NewGuid() },
            item with { UserId = Guid.NewGuid() },
            item with { DeviceId = Guid.NewGuid() },
            item with { CredentialId = Guid.NewGuid() },
            item with { Operation = WriteItemSigner.Delete },
            item with { Type = "HKQuantityTypeIdentifierHeight" },
            item with { Tier = WriteItemSigner.Restricted },
            item with { Confirmation = WriteItemSigner.Auto },
            item with { PayloadHash = new byte[WriteItemSigner.PayloadHashSize] },
            item with { ExpiresAtMs = item.ExpiresAtMs + 1 },
        ];

        Assert.True(WriteItemSigner.Verify(publicKey, item, signature));
        Assert.All(changed, c => Assert.False(WriteItemSigner.Verify(publicKey, c, signature)));
        using var other = SigningKeys.Create();
        Assert.False(WriteItemSigner.Verify(SigningKeys.PublicKeyBytes(other), item, signature));
    }

    [Fact]
    public void Sign_RefusesUnknownValues()
    {
        using var qsk = SigningKeys.Create();
        var item = ItemOf(Vector.GetProperty("cases")[0]);

        Assert.Throws<ArgumentException>(() => WriteItemSigner.Sign(qsk, item with { Operation = "update" }));
        Assert.Throws<ArgumentException>(() => WriteItemSigner.Sign(qsk, item with { Tier = "blocked" }));
        Assert.Throws<ArgumentException>(() => WriteItemSigner.Sign(qsk, item with { Confirmation = "never" }));
        Assert.Throws<ArgumentException>(() => WriteItemSigner.Sign(qsk, item with { PayloadHash = new byte[31] }));
        Assert.Throws<ArgumentException>(() => WriteItemSigner.Sign(qsk, item with { Type = string.Empty }));
    }

    private static WriteItem ItemOf(JsonElement data) => new(
        Guid.Parse(data.Text("write_id")),
        Guid.Parse(data.Text("user_id")),
        Guid.Parse(data.Text("device_id")),
        Guid.Parse(data.Text("credential_id")),
        data.Text("op"),
        data.Text("type"),
        data.Text("tier"),
        data.Text("confirmation"),
        data.Hex("payload_hash"),
        data.GetProperty("expires_at_ms").GetInt64());
}
