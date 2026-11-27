// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Hpke;

namespace VitalStream.Crypto.Tests;

public sealed class HpkeTests : IDisposable
{
    private static readonly byte[] Info = "synthetic info"u8.ToArray();
    private static readonly byte[] Aad = "synthetic aad"u8.ToArray();
    private static readonly byte[] Plaintext = "synthetic plaintext"u8.ToArray();

    private readonly Key recipient = Key.Create(KeyAgreementAlgorithm.X25519);

    public void Dispose() => recipient.Dispose();

    [Fact]
    public void SealThenOpen_ReturnsPlaintext()
    {
        var sealedBox = Vs1Hpke.Seal(recipient.PublicKey, Info, Aad, Plaintext);

        Assert.Equal(Plaintext, Open(recipient, sealedBox.EncapsulatedKey, Info, Aad, sealedBox.Ciphertext));
    }

    [Fact]
    public void Seal_UsesAFreshEphemeralKeyEachTime()
    {
        var first = Vs1Hpke.Seal(recipient.PublicKey, Info, Aad, Plaintext);
        var second = Vs1Hpke.Seal(recipient.PublicKey, Info, Aad, Plaintext);

        Assert.NotEqual(first.EncapsulatedKey, second.EncapsulatedKey);
        Assert.NotEqual(first.Ciphertext, second.Ciphertext);
    }

    [Fact]
    public void Open_RejectsEveryAlteredInput()
    {
        var sealedBox = Vs1Hpke.Seal(recipient.PublicKey, Info, Aad, Plaintext);
        using var stranger = Key.Create(KeyAgreementAlgorithm.X25519);
        var enc = sealedBox.EncapsulatedKey;
        var ct = sealedBox.Ciphertext;

        Assert.Throws<CryptographicException>(() => Open(stranger, enc, Info, Aad, ct));
        Assert.Throws<CryptographicException>(() => Open(recipient, enc, "other info"u8.ToArray(), Aad, ct));
        Assert.Throws<CryptographicException>(() => Open(recipient, enc, Info, "other aad"u8.ToArray(), ct));
        Assert.Throws<CryptographicException>(() => Open(recipient, FlipFirstBit(enc), Info, Aad, ct));
        Assert.Throws<CryptographicException>(() => Open(recipient, enc, Info, Aad, FlipFirstBit(ct)));
        Assert.Throws<CryptographicException>(() => Open(recipient, enc[..31], Info, Aad, ct));
        Assert.Throws<CryptographicException>(() => Open(recipient, enc, Info, Aad, ct[..15]));
    }

    [Fact]
    public void Open_RejectsALowOrderEncapsulatedKey()
    {
        var sealedBox = Vs1Hpke.Seal(recipient.PublicKey, Info, Aad, Plaintext);

        Assert.Throws<CryptographicException>(() => Open(recipient, new byte[32], Info, Aad, sealedBox.Ciphertext));
    }

    [Fact]
    public void Seal_RejectsALowOrderRecipientKey()
    {
        var lowOrder = PublicKey.Import(KeyAgreementAlgorithm.X25519, new byte[32], KeyBlobFormat.RawPublicKey);

        Assert.Throws<CryptographicException>(() => Vs1Hpke.Seal(lowOrder, Info, Aad, Plaintext));
    }

    [Fact]
    public void Seal_RejectsANonX25519Key()
    {
        using var signing = Key.Create(SignatureAlgorithm.Ed25519);

        Assert.Throws<ArgumentException>(() => Vs1Hpke.Seal(signing.PublicKey, Info, Aad, Plaintext));
    }

    private static byte[] Open(Key key, byte[] enc, byte[] info, byte[] aad, byte[] ciphertext)
    {
        var plaintext = new byte[Math.Max(0, ciphertext.Length - Vs1Hpke.TagSize)];
        Vs1Hpke.Open(key, enc, info, aad, ciphertext, plaintext);
        return plaintext;
    }

    private static byte[] FlipFirstBit(byte[] value)
    {
        var copy = (byte[])value.Clone();
        copy[0] ^= 0x01;
        return copy;
    }
}
