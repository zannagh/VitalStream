// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/key-seal.json</c>, shared with the Swift client.</summary>
public sealed class PhoneKeySealVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/key-seal.json");

    private static readonly byte[] RootKey = Vectors.Hex("root_key");

    [Fact]
    public void PrivateKeys_SealAndOpenAsPublished()
    {
        foreach (var entry in Vectors.GetProperty("keys").EnumerateArray())
        {
            var context = KeyContext(entry);

            Assert.Equal(entry.Hex("aad"), context);
            Assert.Equal(entry.Hex("sealed"), PhoneKeySeal.Seal(RootKey, context, entry.Hex("private_key"), entry.Hex("salt")));
            Assert.Equal(entry.Hex("private_key"), OpenKey(entry, context, entry.Hex("sealed")));
        }
    }

    [Fact]
    public void APrivateKeyThatDoesNotMatchItsPublicKey_IsRefused()
    {
        foreach (var entry in Vectors.GetProperty("keys").EnumerateArray())
        {
            Assert.Throws<CryptographicException>(() => OpenKey(entry, KeyContext(entry), entry.Hex("sealed_wrong_private")));
        }
    }

    [Fact]
    public void ASeal_OpensOnlyInItsOwnSlot()
    {
        var entry = Vectors.GetProperty("keys")[1];
        var user = Guid.Parse(entry.Text("user_id"));
        var key = entry.Hex("public_key");
        byte[][] others =
        [
            PhoneKeySeal.KeyContext(Guid.NewGuid(), 3, "sleep", 7, key),
            PhoneKeySeal.KeyContext(user, 4, "sleep", 7, key),
            PhoneKeySeal.KeyContext(user, 3, "vitals", 7, key),
            PhoneKeySeal.KeyContext(user, 3, "sleep", 8, key),
            PhoneKeySeal.KeyContext(user, 3, "sleep", 7, Vectors.GetProperty("keys")[0].Hex("public_key")),
        ];

        Assert.All(others, context => Assert.Throws<CryptographicException>(() => PhoneKeySeal.Open(RootKey, context, entry.Hex("sealed"))));
    }

    [Fact]
    public void DamagedSeals_AreRefused()
    {
        var entry = Vectors.GetProperty("keys")[0];
        var context = KeyContext(entry);
        var whole = entry.Hex("sealed");
        for (var i = 0; i < whole.Length; i += 13)
        {
            var damaged = whole.ToArray();
            damaged[i] ^= 1;
            Assert.Throws<CryptographicException>(() => PhoneKeySeal.Open(RootKey, context, damaged));
        }

        Assert.Throws<CryptographicException>(() => PhoneKeySeal.Open(RootKey, context, whole[..^1]));
        Assert.Throws<CryptographicException>(() => PhoneKeySeal.Open(RootKey, context, [.. whole, 0]));
    }

    [Fact]
    public void TheRecoverySeal_OpensWithTheCodeOnly()
    {
        var entry = Vectors.GetProperty("recovery");
        var code = Vectors.Hex("recovery_code");
        var context = PhoneKeySeal.RecoveryContext(
            Guid.Parse(entry.Text("user_id")),
            Guid.Parse(entry.Text("recovery_id")),
            3,
            entry.Hex("identity_public_key"));

        Assert.Equal(entry.Hex("aad"), context);
        Assert.Equal(entry.Hex("sealed"), PhoneKeySeal.Seal(code, context, RootKey, entry.Hex("salt")));
        Assert.Equal(RootKey, PhoneKeySeal.Open(code, context, entry.Hex("sealed")));
        code[0] ^= 1;
        Assert.Throws<CryptographicException>(() => PhoneKeySeal.Open(code, context, entry.Hex("sealed")));
    }

    [Fact]
    public void TwoSeals_OfOneKey_Differ()
    {
        var context = KeyContext(Vectors.GetProperty("keys")[0]);

        Assert.NotEqual(PhoneKeySeal.Seal(RootKey, context, RootKey), PhoneKeySeal.Seal(RootKey, context, RootKey));
    }

    private static byte[] OpenKey(JsonElement entry, byte[] context, byte[] sealedKey) =>
        PhoneKeySeal.OpenPrivateKey(RootKey, context, entry.Text("target"), entry.Hex("public_key"), sealedKey);

    private static byte[] KeyContext(JsonElement entry) => PhoneKeySeal.KeyContext(
        Guid.Parse(entry.Text("user_id")),
        long.Parse(entry.Text("key_epoch"), CultureInfo.InvariantCulture),
        entry.Text("target"),
        long.Parse(entry.Text("group_epoch"), CultureInfo.InvariantCulture),
        entry.Hex("public_key"));
}
