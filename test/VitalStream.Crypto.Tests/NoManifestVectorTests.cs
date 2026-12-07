// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Sync;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/no-manifest.json</c>, shared with the Swift client.</summary>
public sealed class NoManifestVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/no-manifest.json");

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
    public void Accepted_SignAndVerifyAsPublished()
    {
        using var qsk = SigningKeys.FromSeed(Vectors.Hex("queue_signing_seed"));
        Assert.Equal(Vectors.Hex("queue_signing_public_key"), SigningKeys.PublicKeyBytes(qsk));
        Assert.Equal(long.Parse(Vectors.Text("max_age_ms"), CultureInfo.InvariantCulture), (long)NoManifestStatement.MaxAge.TotalMilliseconds);
        var entries = Vectors.GetProperty("accepted").EnumerateArray().ToList();
        Assert.Equal(3, entries.Count);

        foreach (var entry in entries)
        {
            var user = Guid.Parse(entry.Text("user_id"));
            var issuedAt = Number(entry, "issued_at_ms");

            Assert.Equal(entry.Hex("message"), NoManifestStatement.Message(user, issuedAt, entry.Hex("challenge")));
            Assert.Equal(entry.Hex("signature"), NoManifestStatement.Sign(qsk, user, issuedAt, entry.Hex("challenge")));
            Assert.True(Verify(entry), entry.Text("name"));
        }
    }

    [Theory]
    [MemberData(nameof(RefusedNames))]
    public void Refused_DoNotVerify(string name)
    {
        var entry = Vectors.GetProperty("refused").EnumerateArray().Single(e => e.Text("name") == name);

        Assert.False(Verify(entry));
    }

    [Fact]
    public void Sign_RefusesAChallengeOfAnotherLength()
    {
        using var qsk = SigningKeys.FromSeed(Vectors.Hex("queue_signing_seed"));

        Assert.Throws<ArgumentException>(() => NoManifestStatement.Sign(qsk, Guid.NewGuid(), 1, new byte[31]));
    }

    private static bool Verify(JsonElement entry) =>
        NoManifestStatement.Verify(
            Vectors.Hex("queue_signing_public_key"),
            Guid.Parse(entry.Text("user_id")),
            Number(entry, "issued_at_ms"),
            entry.Hex("challenge"),
            entry.Hex("signature"),
            DateTimeOffset.FromUnixTimeMilliseconds(Number(entry, "now_ms")));

    private static long Number(JsonElement entry, string name) => long.Parse(entry.Text(name), CultureInfo.InvariantCulture);
}
