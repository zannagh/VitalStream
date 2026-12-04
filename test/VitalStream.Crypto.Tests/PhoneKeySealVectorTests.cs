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

    public static TheoryData<string> RefusedNames()
    {
        var data = new TheoryData<string>();
        foreach (var entry in Vectors.GetProperty("refused").EnumerateArray())
        {
            data.Add(entry.Text("name"));
        }

        return data;
    }

    [Fact]
    public void Accepted_SealAndOpenAsPublished()
    {
        foreach (var entry in Vectors.GetProperty("accepted").EnumerateArray())
        {
            var context = Context(entry);

            Assert.Equal(entry.Hex("aad"), context.Encoded);
            Assert.Equal(entry.Hex("sealed"), PhoneKeySeal.Seal(entry.Hex("secret"), context, entry.Hex("plain"), entry.Hex("salt")));
            Assert.Equal(entry.Hex("plain"), PhoneKeySeal.Open(entry.Hex("secret"), context, entry.Hex("sealed")));
        }
    }

    [Theory]
    [MemberData(nameof(RefusedNames))]
    public void Refused_DoNotOpen(string name)
    {
        var entry = Vectors.GetProperty("refused").EnumerateArray().Single(e => e.Text("name") == name);

        Assert.Throws<CryptographicException>(() => PhoneKeySeal.Open(entry.Hex("secret"), Context(entry), entry.Hex("sealed")));
    }

    [Fact]
    public void WhatDoesNotBelongInASlot_IsNotSealed()
    {
        var entries = Vectors.GetProperty("accepted").EnumerateArray().ToList();
        foreach (var entry in entries.Where(e => e.Text("kind") == "key"))
        {
            Assert.Throws<CryptographicException>(
                () => PhoneKeySeal.Seal(entry.Hex("secret"), Context(entry), Vectors.Hex("wrong_private_key")));
        }

        foreach (var entry in entries)
        {
            Assert.Throws<CryptographicException>(() => PhoneKeySeal.Seal(new byte[entry.Text("kind") == "key" ? 20 : 32], Context(entry), entry.Hex("plain")));
            Assert.Throws<CryptographicException>(() => PhoneKeySeal.Seal(entry.Hex("secret"), Context(entry), entry.Hex("plain")[..31]));
        }
    }

    [Fact]
    public void TwoSeals_OfOneKey_Differ()
    {
        var entry = Vectors.GetProperty("accepted")[0];
        var first = PhoneKeySeal.Seal(entry.Hex("secret"), Context(entry), entry.Hex("plain"));

        Assert.NotEqual(first, PhoneKeySeal.Seal(entry.Hex("secret"), Context(entry), entry.Hex("plain")));
    }

    private static KeySealContext Context(JsonElement entry)
    {
        var user = Guid.Parse(entry.Text("user_id"));
        var epoch = Long(entry, "key_epoch");
        return entry.Text("kind") == "key"
            ? KeySealContext.Key(user, epoch, entry.Text("target"), Long(entry, "group_epoch"), entry.Hex("public_key"))
            : KeySealContext.Recovery(user, Guid.Parse(entry.Text("recovery_id")), epoch, entry.Hex("public_key"));
    }

    private static long Long(JsonElement element, string name) => long.Parse(element.Text(name), CultureInfo.InvariantCulture);
}
