// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/key-handoff.json</c>: the server seals its keys to the phone exactly as published.</summary>
public sealed class KeyHandoffVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/key-handoff.json");

    [Fact]
    public void Seal_IsTheVectorByteForByte()
    {
        var context = Context();
        using var phone = Key.Import(KeyAgreementAlgorithm.X25519, Vectors.Hex("phone_private_key"), KeyBlobFormat.RawPrivateKey);
        using var ephemeral = Key.Import(
            KeyAgreementAlgorithm.X25519,
            Vectors.Hex("ephemeral_private_key"),
            KeyBlobFormat.RawPrivateKey);
        var sealedVector = Vectors.GetProperty("sealed");

        var sealedHandoff = KeyHandoff.Seal(phone.PublicKey, context, Vectors.Hex("identity_seed"), Groups(), ephemeral);

        Assert.Equal(Vectors.Hex("info"), context.ToHpkeInfo());
        Assert.Equal(Vectors.Hex("payload"), KeyHandoff.Payload(Vectors.Hex("identity_seed"), Groups()));
        Assert.Equal(sealedVector.Hex("enc"), sealedHandoff.EncapsulatedKey);
        Assert.Equal(sealedVector.Hex("ciphertext"), sealedHandoff.Ciphertext);
    }

    /// <summary>The key handed over is the old server identity key that signs the handover in phone-manifest.json.</summary>
    [Fact]
    public void HandedOverIdentity_IsTheKeyThatSignsTheHandover()
    {
        var handover = VectorFile.Load("vs1/phone-manifest.json")
            .GetProperty("manifests")
            .EnumerateArray()
            .Single(m => m.Text("name") == "handover");
        var oldManifest = VectorFile.Load("vs1/manifest.json").GetProperty("manifests")[0];

        Assert.Equal(handover.Hex("previous_identity_seed"), Vectors.Hex("identity_seed"));
        Assert.Equal(handover.Hex("previous_hash"), Vectors.Hex("old_manifest_hash"));
        Assert.Equal(oldManifest.Text("counter"), Vectors.Text("old_counter"));
    }

    [Fact]
    public void Seal_RefusesKeysOutOfOrderTwiceOrOfTheWrongLength()
    {
        using var phone = Key.Create(KeyAgreementAlgorithm.X25519);
        var groups = Groups();
        var seed = Vectors.Hex("identity_seed");

        Assert.Throws<ArgumentException>(() => KeyHandoff.Seal(phone.PublicKey, Context(), seed, [groups[2], groups[0]]));
        Assert.Throws<ArgumentException>(() => KeyHandoff.Seal(phone.PublicKey, Context(), seed, [groups[0], groups[0]]));
        var epochZero = groups[0] with { GroupEpoch = 0 };
        var shortKey = groups[0] with { PrivateKey = new byte[31] };
        Assert.Throws<ArgumentException>(() => KeyHandoff.Seal(phone.PublicKey, Context(), seed, [epochZero]));
        Assert.Throws<ArgumentException>(() => KeyHandoff.Seal(phone.PublicKey, Context(), seed, [shortKey]));
        Assert.Throws<ArgumentException>(() => KeyHandoff.Seal(phone.PublicKey, Context(), seed[..31], groups));
    }

    private static KeyHandoffContext Context() => new(
        Guid.Parse(Vectors.Text("user_id")),
        Guid.Parse(Vectors.Text("move_id")),
        long.Parse(Vectors.Text("old_counter"), CultureInfo.InvariantCulture),
        Vectors.Hex("old_manifest_hash"));

    private static List<HandoffGroupKey> Groups() =>
    [
        .. Vectors.GetProperty("groups").EnumerateArray().Select(g => new HandoffGroupKey(
            g.Text("group"),
            long.Parse(g.Text("group_epoch"), CultureInfo.InvariantCulture),
            g.Hex("private_key"))),
    ];
}
