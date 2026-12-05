// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Crypto.PhoneKeys;
using static VitalStream.Crypto.Tests.PhoneManifestVectorReader;

namespace VitalStream.Crypto.Tests;

/// <summary>
/// What the server adds to the correction checks, on <c>vs1/time-correction.json</c>: telling a correction apart, and a run
/// that starts with the account's genesis (<see cref="PhoneManifestCorrections.VerifyGenesis"/>).
/// </summary>
public sealed class PhoneManifestCorrectionGenesisTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/time-correction.json");

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(Long(Vectors, "now_unix"));

    [Fact]
    public void IsCorrection_OnlyForTheClosingManifestOfARun()
    {
        var confirmed = Vectors.GetProperty("checks").EnumerateArray().Where(e => e.Text("expect") == "confirm").ToList();
        Assert.NotEmpty(confirmed);

        foreach (var entry in confirmed)
        {
            var run = Run(entry);
            Assert.True(PhoneManifestCorrections.IsCorrection(run[^1]), entry.Text("name"));
            Assert.All(run.SkipLast(1), signed => Assert.False(PhoneManifestCorrections.IsCorrection(signed)));
        }

        Assert.False(PhoneManifestCorrections.IsCorrection([1, 2, 3]));
    }

    [Fact]
    public void FutureGenesis_IsTakenWithItsCorrection()
    {
        var entry = Check("future first manifest");

        var correction = PhoneManifestCorrections.VerifyGenesis(Run(entry), User(entry), Now);

        AssertSame(Pin(entry.GetProperty("next_pin")), correction.PendingPin.ConfirmedByOwner());
    }

    [Theory]
    [InlineData("first use of a run that starts with a correction")]
    [InlineData("first-use run that starts in time")]
    public void GenesisRunsTheCorrectionRulesRefuse_AreRefused(string name)
    {
        var entry = Check(name);

        var refused = Assert.Throws<PhoneManifestException>(() => PhoneManifestCorrections.VerifyGenesis(Run(entry), User(entry), Now));

        Assert.Equal(PhoneManifestRefusal.BadCorrection, refused.Refusal);
    }

    [Fact]
    public void RunOfAnotherAccount_IsRefusedAsSuch()
    {
        var entry = Check("future first manifest");

        var refused = Assert.Throws<PhoneManifestException>(() => PhoneManifestCorrections.VerifyGenesis(Run(entry), Guid.NewGuid(), Now));

        Assert.Equal(PhoneManifestRefusal.WrongUser, refused.Refusal);
    }

    private static JsonElement Check(string name) =>
        Vectors.GetProperty("checks").EnumerateArray().Single(e => e.Text("name") == name);

    private static List<byte[]> Run(JsonElement entry) =>
        [.. entry.GetProperty("run").EnumerateArray().Select(r => Convert.FromHexString(r.GetString()!))];

    private static Guid User(JsonElement entry) => Guid.Parse(entry.GetProperty("first_use").Text("user_id"));
}
