// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Crypto.PhoneKeys;
using static VitalStream.Crypto.Tests.PhoneManifestVectorReader;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/time-correction.json</c>, shared with the Swift client.</summary>
public sealed class TimeCorrectionVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/time-correction.json");

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(Long(Vectors, "now_unix"));

    public static TheoryData<string> CheckNames() => Names("checks");

    public static TheoryData<string> TimeNames() => Names("signing_time");

    [Theory]
    [MemberData(nameof(CheckNames))]
    public void Runs_AreHeldForTheOwnerOrRefused(string name)
    {
        var check = Find("checks", name);
        var expect = check.Text("expect");
        if (expect != "confirm")
        {
            var refusal = Enum.Parse<PhoneManifestRefusal>(expect.Replace("_", string.Empty, StringComparison.Ordinal), ignoreCase: true);
            Assert.Equal(refusal, Assert.Throws<PhoneManifestException>(() => Run(check, Now)).Refusal);
            return;
        }

        AssertReviewed(check, Run(check, Now));
    }

    [Fact]
    public void ADeviceWhoseClockIsStillWrong_DecidesTheSame()
    {
        foreach (var check in Vectors.GetProperty("checks").EnumerateArray().Where(c => c.Text("expect") == "confirm"))
        {
            AssertReviewed(check, Run(check, Now.AddDays(3650)));
        }
    }

    [Fact]
    public void ACorrection_IsNeverAcceptedAsAnOrdinaryManifest()
    {
        var check = Find("checks", "the device pinned the future manifest");
        var signed = Convert.FromHexString(check.GetProperty("run")[0].GetString()!);

        var refused = Assert.Throws<PhoneManifestException>(() => PhoneManifestVerifier.Verify(signed, Pin(check.GetProperty("pin")), Now));
        Assert.Equal(PhoneManifestRefusal.BadCorrection, refused.Refusal);
    }

    [Theory]
    [MemberData(nameof(TimeNames))]
    public void SigningTime_IsDecidedAsPublished(string name)
    {
        var entry = Find("signing_time", name);

        var decided = SigningTime.Decide(Long(entry, "now_ms"), Optional(entry, "server_ms"), Optional(entry, "last_ms"));

        Assert.Equal(entry.Text("expect"), decided.Result.ToString(), ignoreCase: true);
        Assert.Equal(Optional(entry, "at_ms"), decided.AtMs);
        Assert.Equal(
            entry.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()!.Replace("_", string.Empty, StringComparison.Ordinal)),
            decided.Reasons.Select(r => r.ToString()),
            StringComparer.OrdinalIgnoreCase);
    }

    private static void AssertReviewed(JsonElement check, PhoneManifestCorrection result)
    {
        var review = check.GetProperty("review");
        AssertSame(Pin(check.GetProperty("next_pin")), result.PendingPin.ConfirmedByOwner());
        Assert.Equal(Optional(review, "last_good_ms"), result.LastGoodAtMs);
        Assert.Equal(Strings(review, "pinned_future_ms"), result.PinnedFutureMs.Select(t => $"{t}"));
        Assert.Equal(review.GetProperty("steps").EnumerateArray().Select(Expected), result.Steps.Select(Actual));
    }

    private static string Expected(JsonElement step) => string.Join(
        '|',
        step.Text("counter"),
        step.Text("signed_at_ms"),
        step.Text("change"),
        step.GetProperty("identity_changed").GetBoolean(),
        step.GetProperty("phone_changed").GetBoolean(),
        string.Join(',', Strings(step, "groups_changed")),
        string.Join(',', Strings(step, "grants_added")),
        string.Join(',', Strings(step, "grants_removed")));

    private static string Actual(CorrectionStep step) => string.Join(
        '|',
        step.Counter,
        step.SignedAtMs,
        (long)step.Change,
        step.IdentityChanged,
        step.PhoneChanged,
        string.Join(',', step.GroupsChanged),
        string.Join(',', step.GrantsAdded),
        string.Join(',', step.GrantsRemoved));

    private static PhoneManifestCorrection Run(JsonElement check, DateTimeOffset now)
    {
        List<byte[]> run = [.. Strings(check, "run").Select(Convert.FromHexString)];
        if (check.TryGetProperty("first_use", out var first))
        {
            return PhoneManifestCorrections.VerifyFirstUse(run, FirstUse(first), now);
        }

        return check.TryGetProperty("v1_pin", out var old)
            ? PhoneManifestCorrections.VerifyHandover(run, old.Hex("signed"), OldPin(old), now)
            : PhoneManifestCorrections.Verify(run, Pin(check.GetProperty("pin")), now);
    }

    private static TheoryData<string> Names(string list)
    {
        var data = new TheoryData<string>();
        foreach (var entry in Vectors.GetProperty(list).EnumerateArray())
        {
            data.Add(entry.Text("name"));
        }

        return data;
    }

    private static JsonElement Find(string list, string name) =>
        Vectors.GetProperty(list).EnumerateArray().Single(e => e.Text("name") == name);

    private static IEnumerable<string> Strings(JsonElement element, string name) =>
        element.GetProperty(name).EnumerateArray().Select(e => e.GetString()!);

    private static long? Optional(JsonElement element, string name) => element.Text(name).Length == 0 ? null : Long(element, name);
}
