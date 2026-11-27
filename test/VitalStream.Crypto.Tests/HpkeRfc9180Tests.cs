// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Crypto.Hpke;

namespace VitalStream.Crypto.Tests;

/// <summary>RFC 9180 Appendix A.2.1, the exact suite VS1 uses.</summary>
public sealed class HpkeRfc9180Tests
{
    private static readonly JsonElement Vector = VectorFile.Load("rfc9180/x25519-sha256-chacha20poly1305-base.json");

    private static readonly KeyAgreementAlgorithm X25519 = KeyAgreementAlgorithm.X25519;

    [Fact]
    public void EphemeralKey_HasPublishedPublicKey()
    {
        using var ephemeral = Key.Import(X25519, Vector.Hex("skEm"), KeyBlobFormat.RawPrivateKey);

        Assert.Equal(Vector.Hex("pkEm"), ephemeral.PublicKey.Export(KeyBlobFormat.RawPublicKey));
    }

    [Fact]
    public void SenderAndRecipient_DeriveThePublishedSharedSecret()
    {
        using var ephemeral = Key.Import(X25519, Vector.Hex("skEm"), KeyBlobFormat.RawPrivateKey);
        using var recipient = Key.Import(X25519, Vector.Hex("skRm"), KeyBlobFormat.RawPrivateKey);
        var enc = Vector.Hex("enc");
        var recipientPublic = Vector.Hex("pkRm");
        var sender = new byte[32];
        var receiver = new byte[32];

        Vs1Hpke.DeriveSharedSecret(ephemeral, recipient.PublicKey, enc, recipientPublic, sender);
        Vs1Hpke.DeriveSharedSecret(
            recipient,
            PublicKey.Import(X25519, enc, KeyBlobFormat.RawPublicKey),
            enc,
            recipientPublic,
            receiver);

        Assert.Equal(Vector.Hex("shared_secret"), sender);
        Assert.Equal(Vector.Hex("shared_secret"), receiver);
    }

    [Fact]
    public void KeySchedule_DerivesThePublishedKeyAndBaseNonce()
    {
        var key = new byte[32];
        var baseNonce = new byte[HpkeContext.NonceSize];

        HpkeContext.KeySchedule(Vector.Hex("shared_secret"), Vector.Hex("info"), key, baseNonce);

        Assert.Equal(Vector.Hex("key"), key);
        Assert.Equal(Vector.Hex("base_nonce"), baseNonce);
    }

    [Fact]
    public void Context_ReproducesEveryPublishedEncryption()
    {
        var expected = Vector.GetProperty("encryptions").EnumerateArray()
            .ToDictionary(e => e.GetProperty("sequence").GetInt32());
        using var context = HpkeContext.FromSharedSecret(Vector.Hex("shared_secret"), Vector.Hex("info"));

        for (var sequence = 0; sequence <= expected.Keys.Max(); sequence++)
        {
            if (!expected.TryGetValue(sequence, out var encryption))
            {
                context.Seal([], []);
                continue;
            }

            Assert.Equal(encryption.Hex("ct"), context.Seal(encryption.Hex("aad"), encryption.Hex("pt")));
        }
    }

    [Fact]
    public void SingleShotSeal_WithPublishedEphemeralKey_ReproducesFirstEncryption()
    {
        var first = Vector.GetProperty("encryptions")[0];
        using var ephemeral = Key.Import(X25519, Vector.Hex("skEm"), KeyBlobFormat.RawPrivateKey);
        var recipient = PublicKey.Import(X25519, Vector.Hex("pkRm"), KeyBlobFormat.RawPublicKey);

        var sealedBox = Vs1Hpke.Seal(recipient, Vector.Hex("info"), first.Hex("aad"), first.Hex("pt"), ephemeral);

        Assert.Equal(Vector.Hex("enc"), sealedBox.EncapsulatedKey);
        Assert.Equal(first.Hex("ct"), sealedBox.Ciphertext);
    }

    [Fact]
    public void SingleShotOpen_OpensFirstPublishedEncryption()
    {
        var first = Vector.GetProperty("encryptions")[0];
        using var recipient = Key.Import(X25519, Vector.Hex("skRm"), KeyBlobFormat.RawPrivateKey);
        var ciphertext = first.Hex("ct");
        var plaintext = new byte[ciphertext.Length - Vs1Hpke.TagSize];

        Vs1Hpke.Open(recipient, Vector.Hex("enc"), Vector.Hex("info"), first.Hex("aad"), ciphertext, plaintext);

        Assert.Equal(first.Hex("pt"), plaintext);
    }
}
