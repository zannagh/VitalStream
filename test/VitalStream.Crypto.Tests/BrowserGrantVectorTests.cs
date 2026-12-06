// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/browser-grant.json</c>, shared with the TypeScript reader and the phone.</summary>
public sealed class BrowserGrantVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/browser-grant.json");

    private static readonly Guid UserId = Guid.Parse(Vectors.Text("user_id"));

    public static TheoryData<string> Names(string list)
    {
        var data = new TheoryData<string>();
        foreach (var entry in Vectors.GetProperty(list).EnumerateArray())
        {
            data.Add(entry.Text("name"));
        }

        return data;
    }

    [Fact]
    public void Limits_AreThePublishedOnes()
    {
        using var identity = SigningKeys.FromSeed(Vectors.Hex("identity_seed"));

        Assert.Equal(Vectors.Hex("identity_public_key"), SigningKeys.PublicKeyBytes(identity));
        Assert.Equal(BrowserGrant.MaxLifetimeMs, Number(Vectors, "max_lifetime_ms"));
        Assert.Equal(BrowserGrant.MaxAheadMs, Number(Vectors, "max_ahead_ms"));
        Assert.Equal(BrowserGrant.MaxEpoch, Number(Vectors, "max_epoch"));
    }

    [Theory]
    [MemberData(nameof(Names), "accepted")]
    public void Accepted_VerifiesReadsBackAndSignsToTheSameBytes(string name)
    {
        var entry = Entry("accepted", name);
        using var identity = SigningKeys.FromSeed(Vectors.Hex("identity_seed"));

        var grant = BrowserGrantVerifier.Verify(entry.Hex("signed"), UserId, Vectors.Hex("identity_public_key"), Number(entry, "now_ms"));

        var expected = entry.GetProperty("grant");
        Assert.Equal(UserId, grant.UserId);
        Assert.Equal(Guid.Parse(expected.Text("grant_id")), grant.GrantId);
        Assert.Equal(Number(expected, "key_epoch"), grant.KeyEpoch);
        Assert.Equal(expected.Hex("receiver_public_key"), grant.ReceiverPublicKey.ToArray());
        Assert.Equal(Groups(expected), grant.Groups);
        Assert.Equal(Guid.Parse(expected.Text("request_id")), grant.RequestId);
        Assert.Equal(Number(expected, "issued_at_ms"), grant.IssuedAtMs);
        Assert.Equal(Number(expected, "expires_at_ms"), grant.ExpiresAtMs);

        // Ed25519 signs deterministically, so signing what was read gives the vector's bytes.
        Assert.Equal(entry.Hex("signed"), BrowserGrantSigner.Sign(grant, identity));
    }

    [Theory]
    [MemberData(nameof(Names), "refused")]
    public void Refused_FailsWithItsReason(string name)
    {
        var entry = Entry("refused", name);

        var refused = Assert.Throws<BrowserGrantException>(() => BrowserGrantVerifier.Verify(
            entry.Hex("signed"), Guid.Parse(entry.Text("user_id")), Vectors.Hex("identity_public_key"), Number(entry, "now_ms")));

        Assert.Equal(entry.Text("reason"), Reason(refused.Refusal));
    }

    [Fact]
    public void Signer_RefusesAGrantThatBreaksAFieldRule()
    {
        using var identity = SigningKeys.FromSeed(Vectors.Hex("identity_seed"));
        var entry = Entry("accepted", "thirty days, three groups");
        var grant = BrowserGrantVerifier.Verify(entry.Hex("signed"), UserId, Vectors.Hex("identity_public_key"), Number(entry, "now_ms"));

        var refused = Assert.Throws<BrowserGrantException>(() => BrowserGrantSigner.Sign(grant with { Groups = [] }, identity));

        Assert.Equal(BrowserGrantRefusal.Malformed, refused.Refusal);
    }

    private static JsonElement Entry(string list, string name) =>
        Vectors.GetProperty(list).EnumerateArray().Single(e => e.Text("name") == name);

    private static List<GrantGroup> Groups(JsonElement grant) =>
        [.. grant.GetProperty("groups").EnumerateArray().Select(g => new GrantGroup(g.Text("group"), Number(g, "group_epoch")))];

    private static string Reason(BrowserGrantRefusal refusal) => refusal switch
    {
        BrowserGrantRefusal.Malformed => "malformed",
        BrowserGrantRefusal.UnknownVersion => "unknown_version",
        BrowserGrantRefusal.OtherAccount => "other_account",
        BrowserGrantRefusal.BadSignature => "bad_signature",
        BrowserGrantRefusal.BadLifetime => "bad_lifetime",
        BrowserGrantRefusal.ClockAhead => "clock_ahead",
        BrowserGrantRefusal.Expired => "expired",
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "A refusal the vector does not name."),
    };

    private static long Number(JsonElement element, string name) => long.Parse(element.Text(name), CultureInfo.InvariantCulture);
}
