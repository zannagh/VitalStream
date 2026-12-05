// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Crypto.PhoneKeys;
using static VitalStream.Crypto.Tests.PhoneManifestVectorReader;

namespace VitalStream.Crypto.Tests;

/// <summary><see cref="PhoneManifestVerifier.VerifyGenesis"/>: the server's first manifest of an account, from the shared vectors.</summary>
public sealed class PhoneManifestGenesisTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/phone-manifest.json");

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(Long(Vectors, "now_unix"));

    [Fact]
    public void Genesis_IsTakenWithItsOwnIdentityKey()
    {
        var entry = Check("first use of a new account");

        var check = PhoneManifestVerifier.VerifyGenesis(entry.Hex("signed"), Guid.Parse(entry.GetProperty("first_use").Text("user_id")), Now);

        AssertSame(Pin(entry.GetProperty("next_pin")), check.Pin!);
    }

    [Fact]
    public void LaterManifest_DoesNotStartAChain()
    {
        var entry = Check("first use of a later manifest");

        var refused = Assert.Throws<PhoneManifestException>(
            () => PhoneManifestVerifier.VerifyGenesis(entry.Hex("signed"), Guid.Parse(entry.GetProperty("first_use").Text("user_id")), Now));

        Assert.Equal(PhoneManifestRefusal.BrokenChain, refused.Refusal);
    }

    [Fact]
    public void GenesisOfAnotherAccount_IsRefusedAsSuch()
    {
        var entry = Check("first use of a new account");

        var refused = Assert.Throws<PhoneManifestException>(() => PhoneManifestVerifier.VerifyGenesis(entry.Hex("signed"), Guid.NewGuid(), Now));

        Assert.Equal(PhoneManifestRefusal.WrongUser, refused.Refusal);
    }

    private static JsonElement Check(string name) =>
        Vectors.GetProperty("checks").EnumerateArray().Single(e => e.Text("name") == name);
}
