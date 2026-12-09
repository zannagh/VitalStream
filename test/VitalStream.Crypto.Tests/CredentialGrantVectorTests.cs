// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/credential-grant.json</c>: the grant the phone signs to re-approve an API key or webhook.</summary>
public sealed class CredentialGrantVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/credential-grant.json");

    private static readonly Guid UserId = Guid.Parse(Vectors.Text("user_id"));

    public static TheoryData<string> Entries(string list)
    {
        var data = new TheoryData<string>();
        foreach (var entry in Vectors.GetProperty(list).EnumerateArray())
        {
            data.Add(entry.Text("name"));
        }

        return data;
    }

    [Fact]
    public void Limits_AreThePublishedOnes() =>
        Assert.Equal(CredentialGrant.MaxLifetimeMs, Number(Vectors, "max_lifetime_ms"));

    [Fact]
    public void TheReceiverKey_HasThePublishedFingerprintAndWords()
    {
        var fingerprint = SigningKeys.Fingerprint(SigningKeys.ApiReceiverRole, Vectors.Hex("receiver_public_key"));

        Assert.Equal(Vectors.Hex("receiver_fingerprint"), fingerprint);
        Assert.Equal(Vectors.GetProperty("receiver_words").EnumerateArray().Select(w => w.GetString()), FingerprintWords.For(fingerprint));
    }

    [Theory]
    [MemberData(nameof(Entries), "accepted")]
    public void Accepted_VerifiesReadsBackSignsToTheSameBytes_AndIsNoBrowserGrant(string name)
    {
        var entry = Entry("accepted", name);
        using var identity = SigningKeys.FromSeed(Vectors.Hex("identity_seed"));
        var identityKey = Vectors.Hex("identity_public_key");
        var now = Number(entry, "now_ms");

        var grant = CredentialGrantVerifier.Verify(entry.Hex("signed"), UserId, identityKey, now);

        var expected = entry.GetProperty("grant");
        Assert.Equal(Guid.Parse(expected.Text("grant_id")), grant.GrantId);
        Assert.Equal(Number(expected, "key_epoch"), grant.KeyEpoch);
        Assert.Equal(expected.Hex("receiver_public_key"), grant.ReceiverPublicKey.ToArray());
        Assert.Equal(Groups(expected), grant.Groups);
        Assert.Equal(Guid.Parse(expected.Text("credential_id")), grant.CredentialId);
        Assert.Equal(Number(expected, "issued_at_ms"), grant.IssuedAtMs);
        Assert.Equal(Number(expected, "expires_at_ms"), grant.ExpiresAtMs);
        Assert.Equal(expected.Text("access"), grant.Access);
        Assert.Equal(entry.Hex("signed"), BrowserGrantSigner.Sign(grant, identity));
        var asBrowser = Assert.Throws<BrowserGrantException>(
            () => BrowserGrantVerifier.Verify(entry.Hex("signed"), UserId, identityKey, now));
        Assert.Equal(BrowserGrantRefusal.Malformed, asBrowser.Refusal);
    }

    [Theory]
    [MemberData(nameof(Entries), "refused")]
    public void Refused_FailsWithItsReason(string name)
    {
        var entry = Entry("refused", name);

        var refused = Assert.Throws<BrowserGrantException>(() => CredentialGrantVerifier.Verify(
            entry.Hex("signed"), Guid.Parse(entry.Text("user_id")), Vectors.Hex("identity_public_key"), Number(entry, "now_ms")));

        Assert.Equal(entry.Text("reason"), Reason(refused.Refusal));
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
